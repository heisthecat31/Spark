using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using EchoVRAPI;
using static Logger;

namespace Spark
{
	/// <summary>
	/// Helper methods for EchoVR's camera write API
	/// </summary>
	class CameraWriteController
	{
		private static string BaseUrl => "http://127.0.0.1:" + (Program.spectateMeController.spectateMe ? SpectateMeController.SPECTATEME_PORT : "6721") + "/";
		private static Dictionary<string, int> playerCameraIndices = new Dictionary<string, int>();
		private static System.Timers.Timer autoFollowTimer;
		public static GoProCamera goProCamera = new GoProCamera();
		public static AiDirectorCamera aiDirectorCamera = new AiDirectorCamera();
		
		public const float Deg2Rad = 1 / 57.29578f;
		public const float Rad2Deg = 57.29578f;

		public CameraWriteController()
		{
			Program.Goal += (_, _) =>
			{
				if (SparkSettings.instance.toggleMinimapAfterGoals)
				{
					Task.Run(async () =>
					{
						await Task.Delay(500);

						SetMinimapVisibility(false);
						await Task.Delay(20);
						SetMinimapVisibility(true);
					});
				}
			};

			Program.JoinedGame += (_) =>
			{
				EchoMemoryCamera.Reset();
				Program.cameraController?.ResumeControl();
				UseCameraControlKeys();
				playerCameraIndices.Clear();
				StartAutoFollowTimer();
			};
			
			Program.LeftGame += (_) =>
			{
				StopAutoFollowTimer();
			};
			
			Program.PlayerJoined += (_, _, _) => { UseCameraControlKeys(); };
			Program.PlayerLeft += (_, _, _) => { UseCameraControlKeys(); };
			Program.PlayerSwitchedTeams += (_, _, _, _) => { UseCameraControlKeys(); };
			Program.Catch += (frame, team, player) =>
			{
				if (SparkSettings.instance.spectatorCamera == 4)
				{
					FollowDischolder(player, SparkSettings.instance.discHolderFollowCamMode == 1, SparkSettings.instance.discHolderFollowRestrictTeam);
				}
			};
		}

		private static void StartAutoFollowTimer()
		{
			StopAutoFollowTimer();
			
			// Only start timer if we're in specific player follow mode
			if (SparkSettings.instance.spectatorCamera == 3 && 
				!string.IsNullOrEmpty(SparkSettings.instance.followPlayerName))
			{
				autoFollowTimer = new System.Timers.Timer(2000); // 10 seconds
				autoFollowTimer.Elapsed += (sender, e) => AutoFollowPlayer();
				autoFollowTimer.AutoReset = true;
				autoFollowTimer.Start();
				LogRow(LogType.File, SimpleSpectateController.LogFile,
					"Started auto-follow timer for player: " + SparkSettings.instance.followPlayerName);
			}
		}

		/// <summary>Who the last "Auto-following" line named, so the 2s timer doesn't repeat itself.</summary>
		private static string lastAutoFollowLogged;

		private static void StopAutoFollowTimer()
		{
			autoFollowTimer?.Stop();
			autoFollowTimer?.Dispose();
			autoFollowTimer = null;
			lastAutoFollowLogged = null;
		}

		private static void AutoFollowPlayer()
		{
			if (Program.lastFrame == null) return;
			
			// Only auto-follow if we're still in the specific player follow mode
			if (SparkSettings.instance.spectatorCamera == 3 && 
				!string.IsNullOrEmpty(SparkSettings.instance.followPlayerName))
			{
				// This runs every two seconds, so only say something when the target actually
				// changes — otherwise it buries everything else in the log.
				if (lastAutoFollowLogged != SparkSettings.instance.followPlayerName)
				{
					lastAutoFollowLogged = SparkSettings.instance.followPlayerName;
					LogRow(LogType.File, SimpleSpectateController.LogFile,
						"Auto-following player: " + SparkSettings.instance.followPlayerName);
				}

				SpectatorCamFindPlayer(SparkSettings.instance.followPlayerName, null, true);
			}
			else
			{
				// Stop timer if we're no longer in follow mode
				StopAutoFollowTimer();
			}
		}

		public static void UseCameraControlKeys()
		{
			try
			{
				SetNameplatesVisibility(!SparkSettings.instance.hideNameplates);
				SetUIVisibility(!SparkSettings.instance.hideEchoVRUI);
				SetMinimapVisibility(!SparkSettings.instance.alwaysHideMinimap);
				SetPlayersMuted();

				switch (SparkSettings.instance.spectatorCamera)
				{
					// auto
					case 0:
						StopAutoFollowTimer();
						break;
					// sideline
					case 1:
						StopAutoFollowTimer();
						SetCameraMode(CameraMode.side);
						break;
					// follow client
					case 2:
						StopAutoFollowTimer();
						if (Program.spectateMeController.spectateMe) SpectatorCamFindPlayer();
						break;
					// follow specific player
					case 3:
						SpectatorCamFindPlayer(SparkSettings.instance.followPlayerName);
						StartAutoFollowTimer(); // Start timer when manually switching to this mode
						break;
					case 4:
						StopAutoFollowTimer();
						FollowDischolder(null, SparkSettings.instance.discHolderFollowCamMode == 1, SparkSettings.instance.discHolderFollowRestrictTeam);
						break;
					case 5:
					// AI director
					case 6:
						StopAutoFollowTimer();
						break;
				}
				goProCamera.Enabled = SparkSettings.instance.spectatorCamera == 5;
				aiDirectorCamera.Enabled = SparkSettings.instance.spectatorCamera == 6;
			}
			catch (Exception ex)
			{
				LogRow(LogType.Error, $"Error with in setting cameras after started spectating\n{ex}");
			}
		}

		public static void SpectatorCamFindPlayer(string playerName = null, CameraMode? mode = null, bool isAutoFollow = false)
		{
			if (Program.lastFrame == null) return;

			playerName ??= Program.lastFrame.client_name;

			if (Program.lastFrame.GetPlayer(playerName) == null)
			{
				if (!isAutoFollow) // Only log if this wasn't an automatic attempt
				{
					LogRow(LogType.File, Program.lastFrame.sessionid, "Requested follow player not in the game.");
				}
				return;
			}

			try
			{
				// try to find player
				Task.Run(async () =>
				{
					bool found = false;
					int foundIndex = 0;

					// try using the cached dictionary of indices first
					if (playerCameraIndices.ContainsKey(playerName))
					{
						SetCameraMode(CameraMode.pov, playerCameraIndices[playerName]);
						await Task.Delay(50);
						(Player minPlayer, float dist) = await CheckNearestPlayer();
						if (!isAutoFollow)
						{
							LoggerEvents.Log(Program.lastFrame, $"Initial player camera distance: {dist:N3} m.  Name: {minPlayer.name}");
						}
						found = minPlayer.name == playerName;
						foundIndex = playerCameraIndices[playerName];
					}

					// loop through all the players twice if we don't find the right one the first time
					int foundTries = 1;
					while (foundTries > 0 && !found)
					{
						for (int i = 0; i < Keyboard.numbers.Length; i++)
						{
							// press the keys to visit a player
							SetCameraMode(CameraMode.pov, i);

							// check if this is the right player
							await Task.Delay(50);

							(Player minPlayer, float dist) = await CheckNearestPlayer();
							if (!isAutoFollow)
							{
								LoggerEvents.Log(Program.lastFrame, $"Player {i} camera distance: {dist:N3} m.  Name: {minPlayer.name}");
							}
							found = minPlayer.name == playerName;
							playerCameraIndices[minPlayer.name] = i;

							// if we found the correct player
							if (found)
							{
								foundIndex = i;
								break;
							}
						}

						foundTries--;
					}

					if (found)
					{
						if (!isAutoFollow)
						{
							LogRow(LogType.File, Program.lastFrame.sessionid, "Correct player found.");
						}
						if (mode != null)
						{
							SetCameraMode((CameraMode)mode, foundIndex);
						}
						else
						{
							switch (SparkSettings.instance.followPlayerCameraMode)
							{
								// Follow
								case 0:
									SetCameraMode(CameraMode.follow, foundIndex);
									break;
								// POV
								case 1:
									SetCameraMode(CameraMode.pov, foundIndex);
									break;
							}
						}
					}
					else if (!isAutoFollow) // Only log failure if this wasn't an automatic attempt
					{
						LogRow(LogType.File, Program.lastFrame.sessionid,
							"Failed to find player, switching to auto instead.");

						SetCameraMode(CameraMode.side);
					}
				});
			}
			catch (Exception ex)
			{
				if (!isAutoFollow) // Only log errors if this wasn't an automatic attempt
				{
					LogRow(LogType.Error, $"Error with finding player camera to follow.\n{ex}");
				}
			}
		}

		private static async Task<(Player, float)> CheckNearestPlayer()
		{
			string result = await FetchUtils.GetRequestAsync(BaseUrl + "session", null);
			if (string.IsNullOrEmpty(result)) return (null, 100);
			Frame frame = JsonConvert.DeserializeObject<Frame>(result);
			if (frame == null) return (null, 100);
			List<Player> players = frame.GetAllPlayers();

			List<Player> sortedList = players
				.OrderBy(p => Vector3.Distance(p.head.Position, frame.player.vr_position.ToVector3())).ToList();

			// debug all player distances
			//sortedList.ForEach(p => LogRow(LogType.File, frame.sessionid, $"{Vector3.Distance(p.head.Position, frame.player.vr_position.ToVector3())}\t{p.name}"));

			Player minPlayer = sortedList.First();
			float dist = Vector3.Distance(minPlayer.head.Position, frame.player.vr_position.ToVector3());
			return (minPlayer, dist);
		}

		public static void SetPlayersMuted()
		{
			if (SparkSettings.instance.mutePlayerComms)
			{
				SetTeamsMuted(true, true);
			}
			else if (SparkSettings.instance.muteEnemyTeam)
			{
				if (Program.connectionState == Program.ConnectionState.InGame && Program.lastFrame != null)
				{
					switch (Program.lastFrame.ClientTeamColor)
					{
						case Team.TeamColor.blue:
							SetTeamsMuted(false, true);
							break;
						case Team.TeamColor.orange:
							SetTeamsMuted(true, false);
							break;
						case Team.TeamColor.spectator:
							SetTeamsMuted(true, true);
							break;
					}
				}
			}
		}

		public static void SetUIVisibility(bool visible)
		{
			Dictionary<string, bool> data = new Dictionary<string, bool>()
			{
				{ "enabled", visible }
			};
			FetchUtils.PostRequestCallback(BaseUrl + "ui_visibility", null, JsonConvert.SerializeObject(data), null);
		}

		public static void SetNameplatesVisibility(bool visible)
		{
			Dictionary<string, object> data = new Dictionary<string, object>()
			{
				{ "enabled", visible }
			};
			FetchUtils.PostRequestCallback(BaseUrl + "nameplates_visibility", null, JsonConvert.SerializeObject(data), null);
		}

		public static void SetMinimapVisibility(bool visible)
		{
			Dictionary<string, object> data = new Dictionary<string, object>()
			{
				{ "enabled", visible }
			};
			FetchUtils.PostRequestCallback(BaseUrl + "minimap_visibility", null, JsonConvert.SerializeObject(data), null);
		}

		public static void SetTeamsMuted(bool blueTeamMuted, bool orangeTeamMuted)
		{
			Dictionary<string, bool> data = new Dictionary<string, bool>()
			{
				{ "blue_team_muted", blueTeamMuted },
				{ "orange_team_muted", orangeTeamMuted },
			};
			FetchUtils.PostRequestCallback(BaseUrl + "team_muted", null, JsonConvert.SerializeObject(data), null);
		}

		public enum CameraMode
		{
			pov,
			level,
			follow,
			side,
			free,
			api
		}

		public static void SetCameraMode(CameraMode mode)
		{
			Dictionary<string, object> data = new Dictionary<string, object>()
			{
				{ "mode", mode.ToString() },
			};
			FetchUtils.PostRequestCallback(BaseUrl + "camera_mode", null, JsonConvert.SerializeObject(data), null);
		}

		public static void SetCameraMode(int playerId)
		{
			Dictionary<string, object> data = new Dictionary<string, object>()
			{
				{ "num", playerId },
			};
			FetchUtils.PostRequestCallback(BaseUrl + "camera_mode", null, JsonConvert.SerializeObject(data), null);
		}

		public static void SetCameraMode(CameraMode mode, int playerId)
		{
			Dictionary<string, object> data = new Dictionary<string, object>()
			{
				{ "mode", mode.ToString() },
				{ "num", playerId },
			};
			FetchUtils.PostRequestCallback(BaseUrl + "camera_mode", null, JsonConvert.SerializeObject(data), null);
		}

		public static async Task<string> SetCameraTransformAsync(CameraTransform data)
		{
			return await FetchUtils.PostRequestAsync(BaseUrl + "camera_transform", null, JsonConvert.SerializeObject(data));
		}

		public static void SetCameraTransform(CameraTransform data)
		{
			FetchUtils.PostRequestCallback(BaseUrl + "camera_transform", null, JsonConvert.SerializeObject(data), null);
		}

		public static void FollowDischolder(Player catchPlayer, bool useFollowCam, bool restrictToClientTeam)
		{
			// if the catchplayer is null, find the player with possession manually
			catchPlayer ??= Program.lastFrame?.GetAllPlayers().FirstOrDefault(p => p.possession) ?? Program.lastFrame?.GetAllPlayers(true).FirstOrDefault();

			if (catchPlayer == null) return;

			Team clientTeam = Program.lastFrame.ClientTeam;
			CameraMode mode = useFollowCam ? CameraMode.follow : CameraMode.pov;

			if (!restrictToClientTeam || catchPlayer.team_color == clientTeam.color || clientTeam.color == Team.TeamColor.spectator)
			{
				SpectatorCamFindPlayer(catchPlayer.name, mode);
			}

			// SetCameraMode(mode);
		}

		public static Quaternion QuaternionLookRotation(Vector3 forward, Vector3 up)
		{
			forward /= forward.Length();

			Vector3 vector = Vector3.Normalize(forward);
			Vector3 vector2 = Vector3.Normalize(Vector3.Cross(up, vector));
			Vector3 vector3 = Vector3.Cross(vector, vector2);
			float m00 = vector2.X;
			float m01 = vector2.Y;
			float m02 = vector2.Z;
			float m10 = vector3.X;
			float m11 = vector3.Y;
			float m12 = vector3.Z;
			float m20 = vector.X;
			float m21 = vector.Y;
			float m22 = vector.Z;


			float num8 = (m00 + m11) + m22;
			Quaternion quaternion = new Quaternion();
			if (num8 > 0f)
			{
				float num = (float)Math.Sqrt(num8 + 1f);
				quaternion.W = num * 0.5f;
				num = 0.5f / num;
				quaternion.X = (m12 - m21) * num;
				quaternion.Y = (m20 - m02) * num;
				quaternion.Z = (m01 - m10) * num;
				return quaternion;
			}

			if ((m00 >= m11) && (m00 >= m22))
			{
				float num7 = (float)Math.Sqrt(((1f + m00) - m11) - m22);
				float num4 = 0.5f / num7;
				quaternion.X = 0.5f * num7;
				quaternion.Y = (m01 + m10) * num4;
				quaternion.Z = (m02 + m20) * num4;
				quaternion.W = (m12 - m21) * num4;
				return quaternion;
			}

			if (m11 > m22)
			{
				float num6 = (float)Math.Sqrt(((1f + m11) - m00) - m22);
				float num3 = 0.5f / num6;
				quaternion.X = (m10 + m01) * num3;
				quaternion.Y = 0.5f * num6;
				quaternion.Z = (m21 + m12) * num3;
				quaternion.W = (m20 - m02) * num3;
				return quaternion;
			}

			float num5 = (float)Math.Sqrt(((1f + m22) - m00) - m11);
			float num2 = 0.5f / num5;
			quaternion.X = (m20 + m02) * num2;
			quaternion.Y = (m21 + m12) * num2;
			quaternion.Z = 0.5f * num5;
			quaternion.W = (m01 - m10) * num2;
			return quaternion;
		}
		
		

		public static float Exponential(float value, float expo)
		{
			if (value < 0)
			{
				return -MathF.Pow(-value, expo);
			}
			else
			{
				return MathF.Pow(value, expo);
			}
		}
	}
}