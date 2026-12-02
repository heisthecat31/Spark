using Newtonsoft.Json;
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Spark
{
	/// <summary>
	/// Crash-safe reading/writing of JSON settings files.
	///
	/// Why this exists: settings used to be written with File.WriteAllText on a background task.
	/// WriteAllText truncates the file first, so if Spark exits (Environment.Exit kills background
	/// threads), crashes, or the PC loses power mid-write, the file is left 0 bytes long or — when
	/// NTFS has committed the new length but not the data — full of null bytes. Either one made
	/// Spark refuse to start.
	///
	/// Writes now go to a temp file that's flushed to disk, then swapped in atomically with the
	/// previous version kept as a .bak. Loads validate the file and fall back to .bak/.tmp, moving
	/// unreadable files out of the way automatically.
	/// </summary>
	internal static class SafeJsonFile
	{
		private const int MaxQuarantinedFiles = 3;

		/// <summary>Atomically replaces <paramref name="path"/> with <paramref name="contents"/>.</summary>
		public static void WriteAtomic(string path, string contents)
		{
			string dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

			string tmp = path + ".tmp";
			string bak = path + ".bak";

			byte[] bytes = new UTF8Encoding(false).GetBytes(contents);
			using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
			{
				fs.Write(bytes, 0, bytes.Length);
				fs.Flush(true);
			}

			if (File.Exists(path) && IsValidJson(path))
			{
				try
				{
					// Atomic swap; the old (known-good) file becomes the backup.
					File.Replace(tmp, path, bak, true);
					return;
				}
				catch (Exception e)
				{
					Console.WriteLine($"File.Replace failed for {path}, falling back to move.\n{e.Message}");
				}
			}

			// No valid existing file (or Replace unsupported): don't let a broken file become the backup.
			File.Move(tmp, path, true);
		}

		/// <summary>
		/// Loads <paramref name="path"/>, recovering from .bak / .tmp if it's missing or corrupt.
		/// Returns null only if nothing usable exists (caller should then use defaults).
		/// <paramref name="existed"/> is true if any settings file was present at all.
		/// </summary>
		public static T LoadWithRecovery<T>(string path, out bool existed) where T : class
		{
			string bak = path + ".bak";
			string tmp = path + ".tmp";
			existed = File.Exists(path) || File.Exists(bak) || File.Exists(tmp);

			if (TryRead(path, out T result)) return result;

			if (File.Exists(path))
			{
				Console.WriteLine($"Settings file {path} is corrupt; attempting recovery.");
				Quarantine(path);
			}

			// A .tmp that parses is a complete newer write that didn't get swapped in before exit.
			foreach (string candidate in new[] { tmp, bak })
			{
				if (TryRead(candidate, out result))
				{
					Console.WriteLine($"Recovered settings from {candidate}");
					try { File.Copy(candidate, path, true); } catch (Exception e) { Console.WriteLine(e.Message); }
					TryDelete(tmp);
					return result;
				}
			}

			TryDelete(tmp);
			return null;
		}

		private static bool TryRead<T>(string path, out T result) where T : class
		{
			result = null;
			try
			{
				if (!File.Exists(path)) return false;
				string json = ReadWithRetry(path);
				if (!LooksLikeJson(json)) return false;
				result = JsonConvert.DeserializeObject<T>(json);
				return result != null;
			}
			catch (Exception e)
			{
				Console.WriteLine($"Couldn't read {path}: {e.Message}");
				result = null;
				return false;
			}
		}

		/// <summary>Retries briefly on sharing violations (e.g. antivirus or a second Spark instance holding the file).</summary>
		private static string ReadWithRetry(string path)
		{
			for (int attempt = 0; ; attempt++)
			{
				try
				{
					return File.ReadAllText(path);
				}
				catch (IOException) when (attempt < 4 && File.Exists(path))
				{
					System.Threading.Thread.Sleep(100);
				}
			}
		}

		private static bool IsValidJson(string path)
		{
			try
			{
				string json = File.ReadAllText(path);
				if (!LooksLikeJson(json)) return false;
				Newtonsoft.Json.Linq.JToken.Parse(json);
				return true;
			}
			catch
			{
				return false;
			}
		}

		/// <summary>Cheap check that rejects empty, whitespace-only and null-byte-filled files.</summary>
		private static bool LooksLikeJson(string text)
		{
			if (string.IsNullOrEmpty(text)) return false;
			string trimmed = text.Trim('\0', ' ', '\t', '\r', '\n', '﻿');
			return trimmed.Length > 0 && (trimmed[0] == '{' || trimmed[0] == '[');
		}

		/// <summary>
		/// Moves a corrupt file aside. Files with no recoverable content (empty / all null bytes) are
		/// just deleted; anything else is kept as name.corrupt-TIMESTAMP.json, newest few only.
		/// </summary>
		private static void Quarantine(string path)
		{
			try
			{
				byte[] bytes = File.ReadAllBytes(path);
				bool junk = bytes.All(b => b == 0 || b == (byte)' ' || b == (byte)'\r' || b == (byte)'\n' || b == (byte)'\t');
				if (junk)
				{
					File.Delete(path);
					Console.WriteLine($"Deleted empty/zeroed settings file {path}");
					return;
				}

				string dir = Path.GetDirectoryName(path) ?? ".";
				string name = Path.GetFileNameWithoutExtension(path);
				string ext = Path.GetExtension(path);
				string dest = Path.Combine(dir, $"{name}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}{ext}");
				File.Move(path, dest, true);
				Console.WriteLine($"Moved corrupt settings file to {dest}");

				foreach (FileInfo old in new DirectoryInfo(dir)
					         .GetFiles($"{name}.corrupt-*{ext}")
					         .OrderByDescending(f => f.LastWriteTimeUtc)
					         .Skip(MaxQuarantinedFiles))
				{
					TryDelete(old.FullName);
				}
			}
			catch (Exception e)
			{
				// Leave it alone (it may just be locked); the next successful save will overwrite it.
				Console.WriteLine($"Couldn't quarantine {path}: {e.Message}");
			}
		}

		private static void TryDelete(string path)
		{
			try { if (File.Exists(path)) File.Delete(path); }
			catch (Exception e) { Console.WriteLine($"Couldn't delete {path}: {e.Message}"); }
		}
	}
}
