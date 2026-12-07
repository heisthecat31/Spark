using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Spark
{
	/// <summary>
	/// Writes the spectator camera straight into echovr.exe's memory, every frame.
	///
	/// The HTTP <c>/camera_transform</c> endpoint only queues the pose onto the game thread
	/// (CDeferredMethodQueue) and each connection is answered once per server tick (~33 ms),
	/// so the camera visibly steps at ~30 Hz. The handler (echovr.exe +0x1655f0) ends up in
	/// +0xd44d80, which just stores the pose in the active CR15NetSpectatorCameraCS instance.
	/// Writing those fields directly has the same effect with no queue and no tick limit.
	///
	/// Hard-coded for the PC build of 2023-05-24 (image size 0x2231000); any other build is
	/// refused. Chain (see EchoSpec/spectator-camera.md):
	///   game     = [echovr.exe + 0x20a31f8]               (singleton, set at startup)
	///   space    = [game + 0xb7c70]                       (CR15NetGame at game+0xb5160, its map gamespace at +0x2b10)
	///   cs       = lookup(space+0x420 table of {hash, system}, count at space+0x450,
	///                     hash 0x66845d16a79233bd "R14NetSpectatorCamera")
	///   check    [cs] == echovr.exe + 0x1cb11f8 (CR15NetSpectatorCameraCS vtable)
	///   inst     = [cs + 0x100] + u16[cs + 0x1e8] * 0x280
	///   inst + 0x3c  mode (pov 0, follow 1, level 2, side 4, free 5, api 6)
	///   inst + 0x50  vertical fov, radians (the API clamps to 0.01..pi/2)
	///   inst + 0x1c8 rotation quaternion xyzw, inst + 0x1d8 position xyz,1
	///
	/// We only write while the camera is in api mode and the in-game Ctrl+L camera editor
	/// (u32 flag at echovr.exe + 0x20d3aec) is closed, so neither is fought.
	/// </summary>
	public static class EchoMemoryCamera
	{
		private const long ExpectedImageSize = 0x2231000;
		private const long GameSingletonRva = 0x20a31f8;
		private const long MapGamespaceOffset = 0xb7c70;
		private const ulong SpectatorCameraHash = 0x66845d16a79233bd;
		private const long SpectatorCameraCsVtableRva = 0x1cb11f8;
		private const long CameraEditorOpenRva = 0x20d3aec;
		private const int InstanceStride = 0x280;
		private const int ModeApi = 6;

		private static IntPtr process = IntPtr.Zero;
		private static int processId;
		private static long moduleBase;
		private static bool wrongBuild;
		private static long cameraSystem;
		private static DateTime nextAttempt = DateTime.MinValue;

		/// <summary>True once the camera system has been found in the running game.</summary>
		public static bool Available => cameraSystem != 0;

		/// <summary>Set when Spark should leave the camera alone (Ctrl+L editor open, or another mode picked in game).</summary>
		public static bool UserHasCamera { get; private set; }

		/// <summary>
		/// Writes the transform. Returns false when the memory path isn't usable (no local game,
		/// other build, not in a match), so the caller can fall back to HTTP.
		/// </summary>
		public static bool TryWrite(CameraTransform t)
		{
			if (!SparkSettings.instance.cameraDirectMemoryWrite) return false;
			if (!EnsureFound()) return false;

			try
			{
				if ((long)ReadU64(cameraSystem) != moduleBase + SpectatorCameraCsVtableRva)
				{
					// The level was unloaded or reloaded: resolve again.
					cameraSystem = 0;
					return false;
				}

				bool editorOpen = ReadU32(moduleBase + CameraEditorOpenRva) != 0;
				ushort count = ReadU16(cameraSystem + 0xfc);
				ushort active = ReadU16(cameraSystem + 0x1e8);
				long array = (long)ReadU64(cameraSystem + 0x100);
				if (count == 0 || active >= count || array == 0) return false;
				long inst = array + active * InstanceStride;

				uint mode = ReadU32(inst + 0x3c);
				UserHasCamera = editorOpen || (mode != ModeApi && mode <= 6);
				if (editorOpen) return true; // handled: deliberately not writing
				if (mode != ModeApi) return false; // let the caller switch to api mode over HTTP

				Quaternion q = t.Rotation;
				Vector3 p = t.Position;
				byte[] pose = new byte[32];
				Buffer.BlockCopy(new[] { q.X, q.Y, q.Z, q.W, p.X, p.Y, p.Z, 1f }, 0, pose, 0, 32);
				if (!Write(inst + 0x1c8, pose)) return false;

				if (t.fovy is float fov)
				{
					fov = Math.Clamp(fov, 0.01f, MathF.PI / 2f);
					Write(inst + 0x50, BitConverter.GetBytes(fov));
				}

				return true;
			}
			catch (Exception)
			{
				cameraSystem = 0;
				return false;
			}
		}

		/// <summary>Forget the cached system (call when a new match loads).</summary>
		public static void Reset()
		{
			cameraSystem = 0;
			nextAttempt = DateTime.MinValue;
		}

		private static bool EnsureFound()
		{
			if (cameraSystem != 0 && process != IntPtr.Zero) return true;
			if (wrongBuild || DateTime.UtcNow < nextAttempt) return false;
			nextAttempt = DateTime.UtcNow.AddSeconds(2);

			try
			{
				if (!Attach()) return false;
				cameraSystem = Resolve();
				if (cameraSystem != 0)
					Logger.LogRow(Logger.LogType.File, $"EchoMemoryCamera: spectator camera at 0x{cameraSystem:X}; writing the camera directly.");
			}
			catch (Exception e)
			{
				Logger.LogRow(Logger.LogType.Error, $"EchoMemoryCamera: attach failed\n{e}");
				cameraSystem = 0;
			}

			return cameraSystem != 0;
		}

		private static bool Attach()
		{
			Process game = Process.GetProcessesByName("echovr").FirstOrDefault();
			if (game == null) return false;
			if (process != IntPtr.Zero && processId == game.Id) return true;

			if (process != IntPtr.Zero) CloseHandle(process);
			process = OpenProcess(PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_VM_OPERATION | PROCESS_QUERY_INFORMATION, false, game.Id);
			if (process == IntPtr.Zero) return false;
			processId = game.Id;

			ProcessModule main = game.MainModule;
			if (main == null) return false;
			moduleBase = (long)main.BaseAddress;
			if (main.ModuleMemorySize != ExpectedImageSize)
			{
				wrongBuild = true;
				Logger.LogRow(Logger.LogType.File, $"EchoMemoryCamera: unknown echovr.exe build (image size 0x{main.ModuleMemorySize:X}); using the HTTP API.");
				return false;
			}

			return true;
		}

		/// <summary>Follows the hard-coded chain to the CR15NetSpectatorCameraCS. 0 when not in a match.</summary>
		private static long Resolve()
		{
			long game = (long)ReadU64(moduleBase + GameSingletonRva);
			if (game == 0) return 0;
			long space = (long)ReadU64(game + MapGamespaceOffset);
			if (space == 0) return 0;
			long table = (long)ReadU64(space + 0x420);
			long count = (long)ReadU64(space + 0x450);
			if (table == 0 || count <= 0 || count > 4096) return 0;

			byte[] entries = ReadBytes(table, (int)count * 16);
			if (entries == null) return 0;
			for (int i = 0; i + 16 <= entries.Length; i += 16)
			{
				if (BitConverter.ToUInt64(entries, i) != SpectatorCameraHash) continue;
				long cs = BitConverter.ToInt64(entries, i + 8);
				return cs != 0 && (long)ReadU64(cs) == moduleBase + SpectatorCameraCsVtableRva ? cs : 0;
			}

			return 0;
		}

		private static byte[] ReadBytes(long address, int size)
		{
			byte[] buf = new byte[size];
			if (!ReadProcessMemory(process, (IntPtr)address, buf, (UIntPtr)size, out UIntPtr read) || (long)read != size) return null;
			return buf;
		}

		private static ulong ReadU64(long a) => BitConverter.ToUInt64(ReadBytes(a, 8) ?? new byte[8], 0);
		private static uint ReadU32(long a) => BitConverter.ToUInt32(ReadBytes(a, 4) ?? new byte[4], 0);
		private static ushort ReadU16(long a) => BitConverter.ToUInt16(ReadBytes(a, 2) ?? new byte[2], 0);

		private static bool Write(long address, byte[] data) =>
			WriteProcessMemory(process, (IntPtr)address, data, (UIntPtr)data.Length, out _);

		private const uint PROCESS_VM_READ = 0x10, PROCESS_VM_WRITE = 0x20, PROCESS_VM_OPERATION = 0x8, PROCESS_QUERY_INFORMATION = 0x400;

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool CloseHandle(IntPtr handle);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr read);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr written);
	}
}
