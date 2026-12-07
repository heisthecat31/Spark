using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using EchoVRAPI;
using Newtonsoft.Json;

namespace Spark
{
	public class CameraController
	{
		public enum Backend
		{
			Builtin,
			WriteAPI
		}

		public Backend backend;

		public Func<CameraTransform, float, Task> OnUpdate;
		public readonly List<Func<CameraTransform, float, Task>> updateCallbacks = new List<Func<CameraTransform, float, Task>>();
		public readonly CameraTransform cameraTransform;
		public int fps = 90;
		private const int MaxWritesInFlight = 3;
		private int writesInFlight;
		private volatile bool writeFailed;
		private volatile bool apiModeSet;
		private readonly Stopwatch apiModeTimer = new Stopwatch();
		private volatile bool memoryApiRequested;

		/// <summary>Let Spark take the camera again after the user switched modes in game.</summary>
		public void ResumeControl()
		{
			memoryApiRequested = false;
			apiModeSet = false;
		}
		private int fetchFailDelayMS = 500;
		private readonly Stopwatch sw = new Stopwatch();
		private readonly Stopwatch frameTimer = new Stopwatch();

		public CameraController()
		{
			backend = Backend.Builtin;
			cameraTransform = new CameraTransform();

			Task.Run(UpdateThread);
		}

		private async Task UpdateThread()
		{
			while (Program.running)
			{
				sw.Restart();

				// if no listeners, don't bother with other stuff
				if (updateCallbacks.Count == 0)
				{
					apiModeSet = false;
					memoryApiRequested = false;
					Thread.Sleep(fetchFailDelayMS);
					continue;
				}

				// fetch the state from the game
				// if (await GetCameraFromGame()) continue;

				// modify the state 
				Stopwatch sw2 = Stopwatch.StartNew();
				try
				{
					foreach (Func<CameraTransform, float, Task> updateCallback in updateCallbacks)
					{
						await updateCallback(cameraTransform, (float)frameTimer.Elapsed.TotalSeconds);
					}

					// for debugging frame time consistency
					// Debug.WriteLine(frameTimer.ElapsedMilliseconds);
					frameTimer.Restart();
				}
				catch (Exception)
				{
				}


				// write the current state to the game
				switch (backend)
				{
					case Backend.Builtin:
					{
						// Same PC as the game: write the pose straight into the spectator camera,
						// every frame, with no HTTP queue (see EchoMemoryCamera).
						bool localGame = !Program.spectateMeController.spectateMe;
						if (localGame && EchoMemoryCamera.TryWrite(cameraTransform)) break;
						if (localGame && EchoMemoryCamera.Available)
						{
							// The memory path works but the camera isn't in api mode. Ask for it once;
							// after that a different mode means the user switched cameras in game
							// (or opened the Ctrl+L editor), so leave the camera alone until
							// ResumeControl() (camera mode re-applied from Spark, or a new match).
							if (!memoryApiRequested)
							{
								memoryApiRequested = true;
								CameraWriteController.SetCameraMode(CameraWriteController.CameraMode.api);
							}

							break;
						}

						// The game answers each request only once per server tick (~33ms), so awaiting
						// every write caps the camera at ~30 updates/s and it visibly stutters. Keep a
						// few writes in flight on parallel connections instead, each carrying the
						// transform as it was at send time.
						if (writeFailed)
						{
							writeFailed = false;
							apiModeSet = false;
							Thread.Sleep(fetchFailDelayMS);
							continue;
						}

						// Re-assert api mode about once a second (not every frame) in case something else switched it.
						if (!apiModeTimer.IsRunning || apiModeTimer.ElapsedMilliseconds > 1000)
						{
							apiModeTimer.Restart();
							apiModeSet = false;
						}

						if (Volatile.Read(ref writesInFlight) < MaxWritesInFlight)
						{
							Interlocked.Increment(ref writesInFlight);
							string body = JsonConvert.SerializeObject(cameraTransform);
							_ = Task.Run(async () =>
							{
								try
								{
									string resp = await FetchUtils.PostRequestAsync("http://127.0.0.1:" + (Program.spectateMeController.spectateMe ? SpectateMeController.SPECTATEME_PORT : "6721") + "/camera_transform", null, body);
									if (string.IsNullOrEmpty(resp)) writeFailed = true;
									else if (!apiModeSet)
									{
										apiModeSet = true;
										CameraWriteController.SetCameraMode(CameraWriteController.CameraMode.api);
									}
								}
								finally
								{
									Interlocked.Decrement(ref writesInFlight);
								}
							});
						}

						break;
					}
					case Backend.WriteAPI:
					{
						// WriteAPI's endpoint is /echovr/camera_transform and takes {position:{X,Y,Z}, rotation:{X,Y,Z,W}}.
						Vector3 wp = cameraTransform.Position;
						Quaternion wr = cameraTransform.Rotation;
						string writeApiBody = JsonConvert.SerializeObject(new
						{
							position = new { wp.X, wp.Y, wp.Z },
							rotation = new { wr.X, wr.Y, wr.Z, wr.W },
						});
						string resp = await FetchUtils.PostRequestAsync("http://127.0.0.1:6723/echovr/camera_transform", null, writeApiBody);
						if (string.IsNullOrEmpty(resp))
						{
							Thread.Sleep(fetchFailDelayMS);
							continue;
						}

						break;
					}
					default:
						throw new ArgumentOutOfRangeException();
				}

				// wait for the interval minus the elapsed time used by this frame
				// this way of iterating guarantees the order of frames, and also prevents overlap of fetch spam when not in a game
				int delay = Math.Clamp((int)(1000f / fps - sw.ElapsedMilliseconds - 3), 0, 1000);
				if (delay > 0)
				{
					Thread.Sleep(delay);
				}
			}
		}

		private async Task<bool> GetCameraFromGame()
		{
			switch (backend)
			{
				case Backend.Builtin:
					string resp = await FetchUtils.GetRequestAsync("http://127.0.0.1:6721/session");
					if (string.IsNullOrEmpty(resp))
					{
						Thread.Sleep(fetchFailDelayMS);
						return true;
					}

					Frame frame = Frame.FromJSON(DateTime.UtcNow, resp, null);
					(Vector3 pos, Quaternion rot) = frame.GetCameraTransform();
					cameraTransform.Position = pos;
					cameraTransform.Rotation = rot;
					break;
				case Backend.WriteAPI:
					string camResp = await FetchUtils.GetRequestAsync("http://127.0.0.1:6723/camera_transform");
					if (string.IsNullOrEmpty(camResp))
					{
						Thread.Sleep(fetchFailDelayMS);
						return true;
					}

					CameraTransform newTransform = JsonConvert.DeserializeObject<CameraTransform>(camResp);
					cameraTransform.Position = newTransform.Position;
					cameraTransform.Rotation = newTransform.Rotation;
					break;
				default:
					throw new ArgumentOutOfRangeException();
			}

			return false;
		}
	}
}