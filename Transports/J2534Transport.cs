// J2534 (SAE J2534-1 v04.04 PassThru) transport for OpenMesser (written for Stellantis Config Messer).
// Added 2026-12-21. GPL-3.0, like the rest of the project.
//
// - ISO 15765 (CAN-TP) at 500 kbit/s with 11-bit ids, which is what PSA's diagnostic CAN uses.
// - PSA's diagnostic CAN is on OBD pins 3 (CAN-H) and 8 (CAN-L), not the standard 6/14. The
//   transport first tries J2534-2 pin switching (ISO15765_PS + J1962_PINS = 0x0308); if the adapter
//   can't do that it falls back to pins 6/14 and says so in the log.
// - READ-ONLY. Only reading services, keep-alives and the default / diagnostic sessions are sent.
//   Writes, security unlock, routines, I/O control, downloads, resets and fault clearing are refused
//   here, before anything reaches the car, whatever the rest of the app asks for.
// - Sends keep-alives (3E for KWP, 3E00 for UDS) once a session is open, like arduino-psa-diag does.
//
// Source is plain C# 5 / .NET Framework 4 so it builds with the csc.exe that ships with Windows.
// Must run as a 32-bit (x86) process: J2534 driver DLLs are 32-bit.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace ZoneTool
{
	internal class J2534Device
	{
		public string Name;
		public string Vendor;
		public string Library;
		public bool Iso15765;
	}

	internal class J2534Transport : ITransport
	{
		public const string Pins38 = "  [pins 3/8 - PSA diag CAN]";
		public const string Pins614 = "  [pins 6/14]";

		// ---- J2534 constants (J2534-1 v04.04, J2534-2) ----
		private const uint ISO15765 = 0x06;
		private const uint ISO15765_PS = 0x8005;
		private const uint FLOW_CONTROL_FILTER = 0x03;
		private const uint SET_CONFIG = 0x02;
		private const uint CLEAR_TX_BUFFER = 0x07;
		private const uint CLEAR_RX_BUFFER = 0x08;
		private const uint CFG_LOOPBACK = 0x03;
		private const uint CFG_ISO15765_BS = 0x1E;
		private const uint CFG_ISO15765_STMIN = 0x1F;
		private const uint CFG_J1962_PINS = 0x8001;
		private const uint RX_TX_MSG_TYPE = 0x01;
		private const uint RX_START_OF_MESSAGE = 0x02;
		private const uint RX_TX_DONE = 0x08;
		private const int ERR_TIMEOUT = 0x09;
		private const int ERR_BUFFER_EMPTY = 0x10;
		private const int MSG_SIZE = 24 + 4128;

		[UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnOpen(IntPtr pName, out uint pDeviceID);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnClose(uint DeviceID);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnConnect(uint DeviceID, uint ProtocolID, uint Flags, uint BaudRate, out uint pChannelID);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnDisconnect(uint ChannelID);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnReadMsgs(uint ChannelID, IntPtr pMsg, ref uint pNumMsgs, uint Timeout);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnWriteMsgs(uint ChannelID, IntPtr pMsg, ref uint pNumMsgs, uint Timeout);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnStartMsgFilter(uint ChannelID, uint FilterType, IntPtr pMaskMsg, IntPtr pPatternMsg, IntPtr pFlowControlMsg, out uint pFilterID);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnStopMsgFilter(uint ChannelID, uint FilterID);
		[UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnIoctl(uint ChannelID, uint IoctlID, IntPtr pInput, IntPtr pOutput);
		[UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] private delegate int FnGetLastError(StringBuilder pErrorDescription);
		[UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)] private delegate int FnReadVersion(uint DeviceID, StringBuilder fw, StringBuilder dll, StringBuilder api);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibrary(string lpFileName);
		[DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)] private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);
		[DllImport("kernel32.dll", SetLastError = true)] private static extern bool FreeLibrary(IntPtr hModule);

		private FnOpen pOpen; private FnClose pClose; private FnConnect pConnect; private FnDisconnect pDisconnect;
		private FnReadMsgs pRead; private FnWriteMsgs pWrite; private FnStartMsgFilter pStartFilter; private FnStopMsgFilter pStopFilter;
		private FnIoctl pIoctl; private FnGetLastError pLastErr; private FnReadVersion pVersion;

		private IntPtr hLib = IntPtr.Zero;
		private uint devId, chanId, filterId;
		private bool devOpen, chanOpen, filterSet, opened;
		private uint protocol = ISO15765;
		private uint txId, rxId;
		private IntPtr msgBuf = IntPtr.Zero;
		private readonly object io = new object();

		private Thread kaThread;
		private volatile bool kaRun;
		private volatile bool closing;   // set by Close(): a running job must stop using the adapter
		private volatile string kaCmd;
		private long lastTrafficMs;
		private readonly Stopwatch clock = Stopwatch.StartNew();

		public Action<string> Log { private get; set; }
		public bool IsOpen { get { return this.opened; } }
		public string PinsInUse = "";

		private void L(string s) { if (this.Log != null) { try { this.Log(s); } catch { } } }

		// ---------------- device discovery ----------------

		public static List<J2534Device> ListDevices()
		{
			List<J2534Device> list = new List<J2534Device>();
			HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			RegistryView[] views = new RegistryView[] { RegistryView.Registry32, RegistryView.Registry64 };
			foreach (RegistryView view in views)
			{
				try
				{
					using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
					using (RegistryKey root = hklm.OpenSubKey(@"SOFTWARE\PassThruSupport.04.04"))
					{
						if (root == null) { continue; }
						foreach (string sub in root.GetSubKeyNames())
						{
							using (RegistryKey k = root.OpenSubKey(sub))
							{
								if (k == null) { continue; }
								string lib = Convert.ToString(k.GetValue("FunctionLibrary") ?? "");
								if (lib.Length == 0 || seen.Contains(lib)) { continue; }
								seen.Add(lib);
								J2534Device d = new J2534Device();
								d.Name = Convert.ToString(k.GetValue("Name") ?? sub);
								if (d.Name.Trim().Length == 0) { d.Name = sub; }
								d.Vendor = Convert.ToString(k.GetValue("Vendor") ?? "");
								d.Library = lib;
								object iso = k.GetValue("ISO15765");
								d.Iso15765 = iso == null || Convert.ToInt32(iso) != 0;
								list.Add(d);
							}
						}
					}
				}
				catch { /* registry view not present (32-bit Windows) */ }
			}
			return list;
		}

		// Entries for the port drop-down: every device twice, pins 3/8 first (that is where PSA's diag CAN is).
		public static List<string> PortEntries()
		{
			List<string> l = new List<string>();
			foreach (J2534Device d in ListDevices())
			{
				l.Add(d.Name + Pins38);
				l.Add(d.Name + Pins614);
			}
			return l;
		}

		// ---------------- ITransport ----------------

		public string Open(string port)
		{
			try
			{
				if (IntPtr.Size != 4)
				{
					return Txt.T("J2534 needs the 32-bit (x86) build of this app; J2534 driver DLLs are 32-bit.");
				}
				if (string.IsNullOrEmpty(port)) { return Txt.T("No J2534 device selected."); }
				bool want38 = port.EndsWith(Pins38);
				string name = port.Replace(Pins38, "").Replace(Pins614, "");
				J2534Device dev = null;
				foreach (J2534Device d in ListDevices()) { if (d.Name == name) { dev = d; break; } }
				if (dev == null) { return Txt.F("J2534 device not found in the registry: {0}", name); }
				this.L("J2534: " + dev.Name + (dev.Vendor.Length > 0 ? " (" + dev.Vendor + ")" : "") + "  DLL " + dev.Library);
				if (!dev.Iso15765) { this.L(Txt.T("J2534 WARN: the driver does not list ISO15765 support in the registry; trying anyway.")); }

				this.hLib = LoadLibrary(dev.Library);
				if (this.hLib == IntPtr.Zero)
				{
					int e = Marshal.GetLastWin32Error();
					return Txt.F("Could not load {0} (Windows error {1}{2}).", dev.Library, e, e == 193 ? Txt.T(": DLL is not 32-bit") : "");
				}
				string missing = this.Bind();
				if (missing != null) { this.Cleanup(); return Txt.F("J2534 DLL is missing {0}.", missing); }

				this.msgBuf = Marshal.AllocHGlobal(MSG_SIZE);
				int rc = this.pOpen(IntPtr.Zero, out this.devId);
				if (rc != 0)
				{
					// If the last program was killed in mid-command, its leftover answer can spoil the
					// first open ("Invalid TAG in device answer"). That open also clears it: try once more.
					this.L(Txt.F("{0} Trying once more.", this.Err("PassThruOpen", rc)));
					Thread.Sleep(300);
					rc = this.pOpen(IntPtr.Zero, out this.devId);
				}
				if (rc != 0) { string m = this.Err("PassThruOpen", rc); this.Cleanup(); return Txt.F("{0} Is the adapter plugged in and not used by another program?", m); }
				this.devOpen = true;
				this.LogVersion();

				string how = null;
				if (want38)
				{
					rc = this.pConnect(this.devId, ISO15765_PS, 0, 500000, out this.chanId);
					if (rc == 0)
					{
						int pr = this.SetConfig(CFG_J1962_PINS, 0x0308);
						if (pr == 0) { this.chanOpen = true; this.protocol = ISO15765_PS; how = Txt.T("pins 3/8 (J2534-2 pin switching)"); }
						else { this.L(this.Err("SET_CONFIG J1962_PINS 3/8", pr)); this.pDisconnect(this.chanId); }
					}
					else
					{
						this.L(this.Err("PassThruConnect ISO15765_PS", rc));
					}
					if (how == null) { this.L(Txt.T("J2534: this adapter can't switch CAN to pins 3/8. Falling back to pins 6/14. If the BSI doesn't answer, use a PSA 3/8 -> 6/14 adapter lead.")); }
				}
				if (how == null)
				{
					rc = this.pConnect(this.devId, ISO15765, 0, 500000, out this.chanId);
					if (rc != 0) { string m = this.Err("PassThruConnect ISO15765 500k", rc); this.Cleanup(); return m; }
					this.chanOpen = true; this.protocol = ISO15765; how = Txt.T("pins 6/14 (standard)");
				}
				this.PinsInUse = how;
				this.SetConfig(CFG_LOOPBACK, 0);
				this.SetConfig(CFG_ISO15765_BS, 0);
				this.SetConfig(CFG_ISO15765_STMIN, 0);
				this.L(Txt.F("J2534: ISO 15765, 500 kbit/s, {0}. READ-ONLY: writes, unlocks, routines and fault clearing are blocked.", how));

				this.opened = true;
				this.kaRun = true;
				this.kaThread = new Thread(this.KeepAliveLoop) { IsBackground = true, Name = "J2534 keep-alive" };
				this.kaThread.Start();
				return "";
			}
			catch (Exception ex)
			{
				this.Cleanup();
				return "J2534: " + ex.Message;
			}
		}

		public void Close()
		{
			this.closing = true;
			this.kaRun = false;
			this.kaCmd = null;
			try { if (this.kaThread != null) { this.kaThread.Join(1500); } } catch { }
			lock (this.io) { this.Cleanup(); }
		}

		public void SelectEcu(string tx, string rx)
		{
			lock (this.io)
			{
				this.kaCmd = null;
				this.atTx = tx;
				this.atRx = rx;
				if (this.closing || !this.chanOpen) { return; }
				uint t = Convert.ToUInt32(tx, 16), r = Convert.ToUInt32(rx, 16);
				if (this.filterSet && t == this.txId && r == this.rxId) { return; }
				if (this.filterSet) { this.pStopFilter(this.chanId, this.filterId); this.filterSet = false; }
				this.txId = t; this.rxId = r;
				IntPtr mask = Marshal.AllocHGlobal(MSG_SIZE), pat = Marshal.AllocHGlobal(MSG_SIZE), fc = Marshal.AllocHGlobal(MSG_SIZE);
				try
				{
					this.PutMsg(mask, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF });
					this.PutMsg(pat, IdBytes(r));
					this.PutMsg(fc, IdBytes(t));
					int rc = this.pStartFilter(this.chanId, FLOW_CONTROL_FILTER, mask, pat, fc, out this.filterId);
					if (rc == 0) { this.filterSet = true; } else { this.L(this.Err("PassThruStartMsgFilter " + tx + ":" + rx, rc)); }
				}
				finally { Marshal.FreeHGlobal(mask); Marshal.FreeHGlobal(pat); Marshal.FreeHGlobal(fc); }
				this.pIoctl(this.chanId, CLEAR_RX_BUFFER, IntPtr.Zero, IntPtr.Zero);
			}
		}

		private string atTx = "", atRx = "";

		public string Send(string cmd, string[] tokens, int maxMs)
		{
			return Recorder.Pass(this.atTx, this.atRx, cmd, delegate() { return this.SendNow(cmd, tokens, maxMs); });
		}

		private string SendNow(string cmd, string[] tokens, int maxMs)
		{
			string c = (cmd ?? "").Replace(" ", "").Trim().ToUpperInvariant();
			if (c.StartsWith(">"))
			{
				string[] p = c.Substring(1).Split(':');
				if (p.Length >= 2) { this.SelectEcu(p[0], p[1]); }
				this.L(c.PadRight(16) + " -> OK");
				return "OK";
			}
			byte[] req = ParseHex(c);
			if (req == null || req.Length == 0)
			{
				this.L(c.PadRight(16) + " -> (not sent: not a diagnostic request)");
				return "";
			}
			string why = Blocked(req);
			if (why != null)
			{
				string nrc = "7F" + req[0].ToString("X2") + "22";
				this.L(c.PadRight(16) + " -> BLOCKED (J2534 read-only: " + why + ")");
				return nrc;
			}
			if (this.closing) { return ""; }
			if (!this.chanOpen || !this.filterSet) { this.L(c.PadRight(16) + " -> (no ECU selected)"); return ""; }

			List<string> answers = new List<string>();
			lock (this.io)
			{
				// Close() may have run while this waited for the lock; the driver is unloaded then.
				if (this.closing || !this.chanOpen) { return ""; }
				this.pIoctl(this.chanId, CLEAR_RX_BUFFER, IntPtr.Zero, IntPtr.Zero);
				int rc = this.WriteOne(req);
				if (rc != 0)
				{
					this.L(c.PadRight(16) + " -> " + this.Err("PassThruWriteMsgs", rc));
					return "";
				}
				long start = this.clock.ElapsedMilliseconds;
				long deadline = start + Math.Max(50, maxMs);
				long hardStop = start + 10000;
				while (!this.closing && this.clock.ElapsedMilliseconds < deadline)
				{
					uint wait = (uint)Math.Max(1, Math.Min(50, deadline - this.clock.ElapsedMilliseconds));
					byte[] resp = this.ReadOne(wait);
					if (resp == null) { continue; }
					string h = Hex(resp);
					if (!Answers(req, resp)) { this.L(c.PadRight(16) + " -> (late, belongs to another question) " + h); continue; }
					answers.Add(h);
					if (resp.Length >= 3 && resp[0] == 0x7F && resp[2] == 0x78)
					{
						deadline = Math.Min(hardStop, Math.Max(deadline, this.clock.ElapsedMilliseconds + 2000));
						continue;
					}
					if (tokens == null) { break; }
					string all = string.Join("", answers.ToArray());
					bool hit = false;
					foreach (string tk in tokens) { if (all.Contains(tk)) { hit = true; break; } }
					if (hit) { break; }
				}
				Interlocked.Exchange(ref this.lastTrafficMs, this.clock.ElapsedMilliseconds);
			}

			string joined = string.Join("", answers.ToArray());
			this.TrackSession(req, joined);
			this.L(c.PadRight(16) + " -> " + string.Join(" ", answers.ToArray()));
			return joined;
		}

		// Is this the answer to this request? One that comes late, after the wait for it ended, must not be
		// taken for the answer to the next question.
		internal static bool Answers(byte[] req, byte[] resp)
		{
			if (resp.Length == 0) { return false; }
			if (resp[0] == 0x7F) { return resp.Length < 2 || resp[1] == req[0]; }
			if (resp[0] != ((req[0] + 0x40) & 0xFF)) { return false; }
			// Reads repeat which record it is.
			int echo = (req[0] == 0x21 || req[0] == 0x1A || req[0] == 0x01 || req[0] == 0x09 || req[0] == 0x35) ? 1 : (req[0] == 0x22) ? 2 : 0;
			for (int i = 1; i <= echo; i++) { if (req.Length > i && resp.Length > i && req[i] != resp[i]) { return false; } }
			return true;
		}

		// ---------------- read-only policy ----------------

		// Returns null if the request may be sent, otherwise the reason it is refused. Allow-list.
		public static string Blocked(byte[] r)
		{
			byte sid = r[0];
			switch (sid)
			{
				case 0x3E: return null;                    // tester present
				case 0x21: return null;                    // KWP read data by local id
				case 0x22: return null;                    // UDS read data by id
				case 0x17: return null;                    // KWP read DTC status
				case 0x18: return null;                    // KWP read DTC by status
				case 0x19: return null;                    // UDS read DTC information
				case 0x1A: return null;                    // KWP read ECU identification
				case 0x23: return null;                    // read memory by address
				case 0x35: return null;                    // PSA BSI parameter-table read (35 <root> 00 00 <n> 11)
				case 0x01: return null;                    // OBD live values (every make, pins 6/14)
				case 0x09: return null;                    // OBD vehicle information (VIN)
				case 0x81: return null;                    // KWP start communication
				case 0x82: return null;                    // KWP stop communication
				case 0x10:
					if (r.Length >= 2 && (r[1] == 0x01 || r[1] == 0x03 || r[1] == 0x81 || r[1] == 0xC0)) { return null; }
					return Txt.F("session {0} (programming/other) not allowed", r.Length >= 2 ? r[1].ToString("X2") : "??");
				case 0x2E: case 0x3B: return Txt.T("write");
				case 0x27: return Txt.T("security unlock");
				case 0x14: return Txt.T("clear fault codes");
				case 0x31: return Txt.T("routine");
				case 0x2F: case 0x30: return Txt.T("output control");
				case 0x11: return Txt.T("ECU reset");
				case 0x34: case 0x36: case 0x37: case 0x3D: return Txt.T("download / memory write");
				case 0x28: case 0x85: return Txt.T("communication / DTC-setting control");
				default: return Txt.F("service {0} is not on the read-only list", sid.ToString("X2"));
			}
		}

		private void TrackSession(byte[] req, string resp)
		{
			if (req[0] == 0x10 && req.Length >= 2)
			{
				if (req[1] == 0xC0 && resp.Contains("50C0")) { this.kaCmd = "3E"; }
				else if (req[1] == 0x03 && resp.Contains("5003")) { this.kaCmd = "3E00"; }
				else if (req[1] == 0x01 || req[1] == 0x81) { this.kaCmd = null; }
			}
			else if (req[0] == 0x82) { this.kaCmd = null; }
		}

		private void KeepAliveLoop()
		{
			while (this.kaRun)
			{
				Thread.Sleep(100);
				string ka = this.kaCmd;
				if (ka == null) { continue; }
				if (this.clock.ElapsedMilliseconds - Interlocked.Read(ref this.lastTrafficMs) < 1000) { continue; }
				if (!Monitor.TryEnter(this.io, 50)) { continue; }
				try
				{
					if (!this.chanOpen || !this.filterSet || this.kaCmd == null) { continue; }
					if (this.WriteOne(ParseHex(ka)) == 0)
					{
						long until = this.clock.ElapsedMilliseconds + 200;
						while (this.clock.ElapsedMilliseconds < until)
						{
							byte[] r = this.ReadOne(50);
							if (r != null && r.Length > 0 && r[0] == 0x7E) { break; }
						}
					}
					Interlocked.Exchange(ref this.lastTrafficMs, this.clock.ElapsedMilliseconds);
				}
				catch { }
				finally { Monitor.Exit(this.io); }
			}
		}

		// ---------------- PassThru helpers ----------------

		private string Bind()
		{
			this.pOpen = this.Fn<FnOpen>("PassThruOpen");
			this.pClose = this.Fn<FnClose>("PassThruClose");
			this.pConnect = this.Fn<FnConnect>("PassThruConnect");
			this.pDisconnect = this.Fn<FnDisconnect>("PassThruDisconnect");
			this.pRead = this.Fn<FnReadMsgs>("PassThruReadMsgs");
			this.pWrite = this.Fn<FnWriteMsgs>("PassThruWriteMsgs");
			this.pStartFilter = this.Fn<FnStartMsgFilter>("PassThruStartMsgFilter");
			this.pStopFilter = this.Fn<FnStopMsgFilter>("PassThruStopMsgFilter");
			this.pIoctl = this.Fn<FnIoctl>("PassThruIoctl");
			this.pLastErr = this.Fn<FnGetLastError>("PassThruGetLastError");
			this.pVersion = this.Fn<FnReadVersion>("PassThruReadVersion");
			if (this.pOpen == null) { return "PassThruOpen"; }
			if (this.pClose == null) { return "PassThruClose"; }
			if (this.pConnect == null) { return "PassThruConnect"; }
			if (this.pDisconnect == null) { return "PassThruDisconnect"; }
			if (this.pRead == null) { return "PassThruReadMsgs"; }
			if (this.pWrite == null) { return "PassThruWriteMsgs"; }
			if (this.pStartFilter == null) { return "PassThruStartMsgFilter"; }
			if (this.pStopFilter == null) { return "PassThruStopMsgFilter"; }
			if (this.pIoctl == null) { return "PassThruIoctl"; }
			return null;
		}

		private T Fn<T>(string name) where T : class
		{
			IntPtr p = GetProcAddress(this.hLib, name);
			if (p == IntPtr.Zero) { return null; }
			return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
		}

		private void LogVersion()
		{
			if (this.pVersion == null) { return; }
			try
			{
				StringBuilder fw = new StringBuilder(256), dll = new StringBuilder(256), api = new StringBuilder(256);
				if (this.pVersion(this.devId, fw, dll, api) == 0) { this.L("J2534: firmware " + fw + ", DLL " + dll + ", API " + api); }
			}
			catch { }
		}

		private string Err(string what, int rc)
		{
			string txt = "";
			try
			{
				if (this.pLastErr != null) { StringBuilder sb = new StringBuilder(256); if (this.pLastErr(sb) == 0) { txt = sb.ToString().Trim(); } }
			}
			catch { }
			return Txt.F("J2534 {0} failed: {1}{2}.", what, ErrName(rc), txt.Length > 0 ? " - " + txt : "");
		}

		private static string ErrName(int rc)
		{
			string[] n = new string[] { "STATUS_NOERROR", "ERR_NOT_SUPPORTED", "ERR_INVALID_CHANNEL_ID", "ERR_INVALID_PROTOCOL_ID", "ERR_NULL_PARAMETER", "ERR_INVALID_IOCTL_VALUE", "ERR_INVALID_FLAGS", "ERR_FAILED", "ERR_DEVICE_NOT_CONNECTED", "ERR_TIMEOUT", "ERR_INVALID_MSG", "ERR_INVALID_TIME_INTERVAL", "ERR_EXCEEDED_LIMIT", "ERR_INVALID_MSG_ID", "ERR_DEVICE_IN_USE", "ERR_INVALID_IOCTL_ID", "ERR_BUFFER_EMPTY", "ERR_BUFFER_FULL", "ERR_BUFFER_OVERFLOW", "ERR_PIN_INVALID", "ERR_CHANNEL_IN_USE", "ERR_MSG_PROTOCOL_ID", "ERR_INVALID_FILTER_ID", "ERR_NO_FLOW_CONTROL", "ERR_NOT_UNIQUE", "ERR_INVALID_BAUDRATE", "ERR_INVALID_DEVICE_ID" };
			return (rc >= 0 && rc < n.Length) ? n[rc] : (Txt.F("error 0x{0}", rc.ToString("X2")));
		}

		private int SetConfig(uint param, uint value)
		{
			IntPtr cfg = Marshal.AllocHGlobal(8), list = Marshal.AllocHGlobal(8);
			try
			{
				Marshal.WriteInt32(cfg, 0, (int)param);
				Marshal.WriteInt32(cfg, 4, (int)value);
				Marshal.WriteInt32(list, 0, 1);
				Marshal.WriteIntPtr(list, 4, cfg);
				return this.pIoctl(this.chanId, SET_CONFIG, list, IntPtr.Zero);
			}
			catch { return 7; }
			finally { Marshal.FreeHGlobal(cfg); Marshal.FreeHGlobal(list); }
		}

		private void PutMsg(IntPtr buf, byte[] data)
		{
			for (int i = 0; i < 24; i += 4) { Marshal.WriteInt32(buf, i, 0); }
			Marshal.WriteInt32(buf, 0, (int)this.protocol);
			Marshal.WriteInt32(buf, 16, data.Length);
			Marshal.Copy(data, 0, new IntPtr(buf.ToInt64() + 24), data.Length);
		}

		private int WriteOne(byte[] payload)
		{
			byte[] d = new byte[4 + payload.Length];
			Array.Copy(IdBytes(this.txId), d, 4);
			Array.Copy(payload, 0, d, 4, payload.Length);
			this.PutMsg(this.msgBuf, d);
			uint n = 1;
			return this.pWrite(this.chanId, this.msgBuf, ref n, 500);
		}

		// One received ISO-TP message from the selected ECU, without its CAN id; null if none yet.
		private byte[] ReadOne(uint timeoutMs)
		{
			uint n = 1;
			int rc = this.pRead(this.chanId, this.msgBuf, ref n, timeoutMs);
			if ((rc != 0 && rc != ERR_TIMEOUT && rc != ERR_BUFFER_EMPTY) || n == 0) { return null; }
			uint rxStatus = (uint)Marshal.ReadInt32(this.msgBuf, 4);
			int size = Marshal.ReadInt32(this.msgBuf, 16);
			if ((rxStatus & (RX_TX_MSG_TYPE | RX_START_OF_MESSAGE | RX_TX_DONE)) != 0) { return null; }
			if (size <= 4 || size > 4128) { return null; }
			byte[] all = new byte[size];
			Marshal.Copy(new IntPtr(this.msgBuf.ToInt64() + 24), all, 0, size);
			uint id = (uint)((all[0] << 24) | (all[1] << 16) | (all[2] << 8) | all[3]);
			if (id != this.rxId) { return null; }
			byte[] p = new byte[size - 4];
			Array.Copy(all, 4, p, 0, p.Length);
			return p;
		}

		private void Cleanup()
		{
			this.opened = false;
			try { if (this.filterSet) { this.pStopFilter(this.chanId, this.filterId); } } catch { }
			this.filterSet = false;
			try { if (this.chanOpen) { this.pIoctl(this.chanId, CLEAR_TX_BUFFER, IntPtr.Zero, IntPtr.Zero); this.pDisconnect(this.chanId); } } catch { }
			this.chanOpen = false;
			try { if (this.devOpen) { this.pClose(this.devId); } } catch { }
			this.devOpen = false;
			try { if (this.msgBuf != IntPtr.Zero) { Marshal.FreeHGlobal(this.msgBuf); } } catch { }
			this.msgBuf = IntPtr.Zero;
			try { if (this.hLib != IntPtr.Zero) { FreeLibrary(this.hLib); } } catch { }
			this.hLib = IntPtr.Zero;
		}

		private static byte[] IdBytes(uint id)
		{
			return new byte[] { (byte)(id >> 24), (byte)(id >> 16), (byte)(id >> 8), (byte)id };
		}

		private static byte[] ParseHex(string s)
		{
			if (s.Length == 0 || (s.Length % 2) != 0) { return null; }
			byte[] b = new byte[s.Length / 2];
			for (int i = 0; i < b.Length; i++)
			{
				int hi = HexVal(s[2 * i]), lo = HexVal(s[2 * i + 1]);
				if (hi < 0 || lo < 0) { return null; }
				b[i] = (byte)((hi << 4) | lo);
			}
			return b;
		}

		private static int HexVal(char ch)
		{
			if (ch >= '0' && ch <= '9') { return ch - '0'; }
			if (ch >= 'A' && ch <= 'F') { return ch - 'A' + 10; }
			if (ch >= 'a' && ch <= 'f') { return ch - 'a' + 10; }
			return -1;
		}

		private static string Hex(byte[] b)
		{
			StringBuilder sb = new StringBuilder(b.Length * 2);
			foreach (byte x in b) { sb.Append(x.ToString("X2")); }
			return sb.ToString();
		}
	}
}
