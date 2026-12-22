// Stellantis Config Messer - split out of the original single ZoneTool.cs (GPL-3.0).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace ZoneTool
{
	// Cross-platform helpers (Linux port). On Windows everything stays next to the .exe like
	// before; on Linux the program files are read-only (AppImage), so settings go to
	// $XDG_CONFIG_HOME and backups/logs/user data to $XDG_DATA_HOME.
	internal static class Plat
	{
		public static readonly bool IsUnix = Environment.OSVersion.Platform == PlatformID.Unix || Environment.OSVersion.Platform == PlatformID.MacOSX || (int)Environment.OSVersion.Platform == 128;

		private static string Xdg(string env, string fallback)
		{
			string v = Environment.GetEnvironmentVariable(env);
			if (string.IsNullOrEmpty(v))
			{
				v = Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "/tmp", fallback);
			}
			string d = Path.Combine(v, "openmesser");
			try { Directory.CreateDirectory(d); } catch { }
			return d;
		}

		// Read-only program directory (bundled zones.json, dtc.json, logo ...).
		public static string AppDir
		{
			get
			{
				// Set by the AppImage launcher (mkbundle'd binaries have no assembly location).
				string e = Environment.GetEnvironmentVariable("SCM_APPDIR");
				return (!string.IsNullOrEmpty(e) && Directory.Exists(e)) ? e : AppDomain.CurrentDomain.BaseDirectory;
			}
		}

		// Writable per-user directory: backups, logs, ripped/overlay data.
		// Windows: Documents, so backups of all app versions end up in one place that is writable
		// even when the program itself sits in Program Files.
		private static string winData;

		public static string DataDir
		{
			get
			{
				if (IsUnix) { return Xdg("XDG_DATA_HOME", ".local/share"); }
				if (winData == null)
				{
					winData = FirstWritable(new string[]
					{
						Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
						Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
					}, AppInfo.Name) ?? AppDir;
				}
				return winData;
			}
		}

		// Where versions called Stellantis Config Messer (up to 13) kept the backups.
		public static List<string> OldBackupDirs
		{
			get
			{
				List<string> r = new List<string> { Path.Combine(AppDir, "backup") };
				if (IsUnix)
				{
					string v = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
					if (string.IsNullOrEmpty(v)) { v = Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "/tmp", ".local/share"); }
					r.Add(Path.Combine(Path.Combine(v, "stellantis-config-messer"), "backup"));
					return r;
				}
				foreach (Environment.SpecialFolder f in new Environment.SpecialFolder[] { Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.LocalApplicationData })
				{
					string d = Environment.GetFolderPath(f);
					if (d.Length > 0) { r.Add(Path.Combine(Path.Combine(d, "Stellantis Config Messer"), "backup")); }
				}
				return r;
			}
		}

		// First parent in which the sub-folder can be created and written to, or null.
		public static string FirstWritable(string[] parents, string sub)
		{
			foreach (string parent in parents)
			{
				if (string.IsNullOrEmpty(parent)) { continue; }
				try
				{
					string d = Path.Combine(parent, sub);
					Directory.CreateDirectory(d);
					string probe = Path.Combine(d, ".write-test");
					File.WriteAllText(probe, "");
					File.Delete(probe);
					return d;
				}
				catch { /* read-only or blocked (e.g. Controlled folder access): try the next one */ }
			}
			return null;
		}

		// Copy backups an older version left next to the program. Never overwrites, never deletes.
		public static int CopyOldBackups(string from, string to)
		{
			int n = 0;
			try
			{
				if (!Directory.Exists(from) || Path.GetFullPath(from) == Path.GetFullPath(to)) { return 0; }
				string root = Path.GetFullPath(from).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
				foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
				{
					string dst = Path.Combine(to, f.Substring(root.Length));
					if (File.Exists(dst)) { continue; }
					Directory.CreateDirectory(Path.GetDirectoryName(dst));
					File.Copy(f, dst);
					n++;
				}
			}
			catch { }
			return n;
		}

		public static string ConfigDir { get { return IsUnix ? Xdg("XDG_CONFIG_HOME", ".config") : AppDir; } }

		// A data file: a copy in the user's data dir overrides the bundled one.
		public static string Res(string name)
		{
			try
			{
				string u = Path.Combine(DataDir, name);
				if (File.Exists(u)) { return u; }
			}
			catch { }
			return Path.Combine(AppDir, name);
		}

		public static void OpenUrl(string url)
		{
			try
			{
				if (!IsUnix) { Process.Start(url); return; }
				ProcessStartInfo psi = new ProcessStartInfo("xdg-open", "\"" + url + "\"") { UseShellExecute = false };
				// Don't leak the AppImage's bundled runtime into the browser process.
				foreach (string k in new string[] { "LD_LIBRARY_PATH", "MONO_PATH", "MONO_CONFIG", "MONO_CFG_DIR", "MONO_GAC_PREFIX" })
				{
					if (psi.EnvironmentVariables.ContainsKey(k)) { psi.EnvironmentVariables.Remove(k); }
				}
				Process.Start(psi);
			}
			catch { }
		}

		// Serial ports. Linux: USB CDC (ttyACM, genuine Arduino) and USB-serial (ttyUSB, CH340/FTDI
		// clones), plus legacy ttyS ports that actually exist in sysfs with a real device.
		public static string[] PortNames()
		{
			if (!IsUnix) { return SerialPort.GetPortNames(); }
			List<string> list = new List<string>();
			try
			{
				foreach (string pat in new string[] { "ttyACM*", "ttyUSB*", "rfcomm*" })
				{
					list.AddRange(Directory.GetFiles("/dev", pat));
				}
			}
			catch { }
			return list.Distinct().ToArray();
		}

		// Best-effort USB description of a Linux tty from sysfs: "vvvv:pppp Manufacturer Product".
		public static string UsbInfo(string dev)
		{
			try
			{
				string name = Path.GetFileName(dev);
				string cur = Path.Combine("/sys/class/tty", name, "device");
				if (!Directory.Exists(cur)) { return ""; }
				// sysfs entries are symlinks; walk up from the resolved path until a USB device node.
				string real = ReadLinkFull(cur);
				for (int i = 0; i < 6 && !string.IsNullOrEmpty(real); i++)
				{
					string vid = Path.Combine(real, "idVendor");
					if (File.Exists(vid))
					{
						string v = File.ReadAllText(vid).Trim();
						string pr = File.Exists(Path.Combine(real, "idProduct")) ? File.ReadAllText(Path.Combine(real, "idProduct")).Trim() : "";
						string mf = File.Exists(Path.Combine(real, "manufacturer")) ? File.ReadAllText(Path.Combine(real, "manufacturer")).Trim() : "";
						string pn = File.Exists(Path.Combine(real, "product")) ? File.ReadAllText(Path.Combine(real, "product")).Trim() : "";
						return (v + ":" + pr + " " + mf + " " + pn).Trim();
					}
					real = Path.GetDirectoryName(real);
				}
			}
			catch { }
			return "";
		}

		private static string ReadLinkFull(string path)
		{
			try
			{
				// Mono.Unix is not referenced; resolve via /proc-free trick: readlink -f.
				ProcessStartInfo psi = new ProcessStartInfo("readlink", "-f \"" + path + "\"") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
				using (Process pr = Process.Start(psi))
				{
					string o = pr.StandardOutput.ReadToEnd().Trim();
					pr.WaitForExit(2000);
					return o;
				}
			}
			catch { return ""; }
		}

		// Fonts: Consolas / Segoe UI rarely exist on Linux and Mono would fall back to a
		// proportional font, which breaks the hex columns.
		public static readonly string MonoFont = IsUnix ? FontFamily.GenericMonospace.Name : "Consolas";
		public static readonly string UiFont = IsUnix ? FontFamily.GenericSansSerif.Name : "Segoe UI";

		public static bool LooksLikeArduino(string info)
		{
			string i = (info ?? "").ToLowerInvariant();
			return i.StartsWith("2341:") || i.StartsWith("2a03:") || i.StartsWith("1a86:") || i.StartsWith("0403:") || i.StartsWith("10c4:")
				|| i.Contains("arduino") || i.Contains("ch340") || i.Contains("ftdi") || i.Contains("usb serial") || i.Contains("usb-serial");
		}
	}
	// Token: 0x02000007 RID: 7
	internal static class Cfg
	{
		// Token: 0x17000001 RID: 1
		// (get) Token: 0x06000012 RID: 18 RVA: 0x00002AA8 File Offset: 0x00000CA8
		private static string Path_
		{
			get
			{
				return Path.Combine(Plat.ConfigDir, "OpenMesser.ini");
			}
		}

		// The settings of a version before the program got its new name, when there are no new ones yet.
		private static string ReadFrom
		{
			get
			{
				string old = Path.Combine(Plat.ConfigDir, "StellantisConfigMesser.ini");
				return (!File.Exists(Cfg.Path_) && File.Exists(old)) ? old : Cfg.Path_;
			}
		}

		// Token: 0x06000013 RID: 19 RVA: 0x00002AD0 File Offset: 0x00000CD0
		public static void Load()
		{
			try
			{
				if (File.Exists(Cfg.ReadFrom))
				{
					foreach (string text in File.ReadAllLines(Cfg.ReadFrom))
					{
						string text2 = text.Trim();
						if (text2.Length != 0 && !text2.StartsWith("#") && !text2.StartsWith("["))
						{
							int num = text2.IndexOf('=');
							if (num >= 0)
							{
								string a = text2.Substring(0, num).Trim().ToLower();
								string text3 = text2.Substring(num + 1).Trim();
								if (a == "lang")
								{
									Cfg.Lang = ((text3 == "en") ? "en" : "fi");
								}
								else if (a == "transport")
								{
									Cfg.Transport = text3;
								}
								else if (a == "port")
								{
									Cfg.Port = text3;
								}
								else if (a == "pin")
								{
									Cfg.Pin = (text3 == "1" || text3.ToLower() == "true");
								}
								else if (a == "car")
								{
									Cfg.Car = text3;
								}
								else if (a == "doorshut")
								{
									Cfg.DoorShut = text3;
								}
								else if (a == "onlydecoded")
								{
									Cfg.OnlyDecoded = (text3 == "1" || text3.ToLower() == "true");
								}
							}
						}
					}
				}
			}
			catch
			{
			}
		}

		// Token: 0x06000014 RID: 20 RVA: 0x00002C74 File Offset: 0x00000E74
		public static void Save()
		{
			try
			{
				StringBuilder stringBuilder = new StringBuilder();
				stringBuilder.AppendLine("# OpenMesser settings");
				stringBuilder.AppendLine("[settings]");
				stringBuilder.AppendLine("lang=" + Cfg.Lang);
				stringBuilder.AppendLine("transport=" + Cfg.Transport);
				stringBuilder.AppendLine("port=" + Cfg.Port);
				stringBuilder.AppendLine("# pin=1 enables the immobiliser PIN-read button (your own car only)");
				stringBuilder.AppendLine("pin=" + (Cfg.Pin ? "1" : "0"));
				stringBuilder.AppendLine("# onlydecoded=1 hides raw-hex-only zones and the raw hex string");
				stringBuilder.AppendLine("onlydecoded=" + (Cfg.OnlyDecoded ? "1" : "0"));
				stringBuilder.AppendLine("# doorshut=<sliding door module part>:1 (Active means shut) or :0, from the door test");
				stringBuilder.AppendLine("doorshut=" + Cfg.DoorShut);
				stringBuilder.AppendLine("# car=code of the car pack used last, such as A0");
				stringBuilder.AppendLine("car=" + Cfg.Car);
				File.WriteAllText(Cfg.Path_, stringBuilder.ToString(), new UTF8Encoding(false));
			}
			catch
			{
			}
		}

		// Token: 0x0400001E RID: 30
		// Finnish only for a Finnish Windows; everyone else starts in English (the saved setting wins).
		public static string Lang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fi" ? "fi" : "en";

		// Token: 0x0400001F RID: 31
		public static string Transport = "Arduino";

		// Token: 0x04000020 RID: 32
		public static string Port = "";

		// Token: 0x04000021 RID: 33
		public static bool Pin = false;

		public static bool OnlyDecoded = true;

		// See DoorMemory.
		public static string DoorShut = "";

		// See Cars.
		public static string Car = "";
	}
}
