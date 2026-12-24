// Sessions: every question to the car and every answer, with its time, in a plain text file. A session can be
// replayed without a car, compared with a later one, and copied without the VIN for others. No window here.
// C# 5 / .NET 4. GPL-3.0.
//
// The file (UTF-8, tab-separated):
//   line 1   OpenMesser session 1
//   line 2   JSON: started (local time with offset), app, source, demo, shared
//   others   <ms since start> <tx> <rx> <ms it took> <request> <answer>      hex, no spaces; no answer = empty
//            <ms since start> ! <kind> <text>                                 kind: car, vin, note
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ZoneTool
{
	internal class Exchange
	{
		public long Ms;
		public string Tx = "", Rx = "";
		public int Took;
		public string Request = "", Answer = "";

		public string Address { get { return this.Tx + ":" + this.Rx; } }

		public string Line() { return this.Ms + "\t" + this.Tx + "\t" + this.Rx + "\t" + this.Took + "\t" + this.Request + "\t" + this.Answer; }

		// A real answer, not a refusal or silence.
		public bool Positive { get { return this.Answer.Length >= 2 && this.Request.Length >= 2 && Hex.Find(this.Answer, Sid(this.Request)) >= 0; } }

		private static string Sid(string request)
		{
			int v;
			return int.TryParse(request.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) ? ((v + 0x40) & 0xFF).ToString("X2") : "??";
		}
	}

	internal class SessionNote { public long Ms; public string Kind = ""; public string Text = ""; }

	internal class Session
	{
		public const string Extension = ".omsession";
		private const string Magic = "OpenMesser session ";

		public string Path = "";
		public DateTimeOffset Started;
		public string App = "";
		public string Source = "";
		public bool Demo;
		public bool Shared;              // a copy without the VIN
		public string CarCode = "", CarName = "", Vin = "";
		public int Damaged;              // lines that couldn't be read
		public int Count;                // exchanges, also when only the head was loaded
		public long LengthMs;
		public List<Exchange> Items = new List<Exchange>();
		public List<SessionNote> Notes = new List<SessionNote>();

		public static string Folder { get { return System.IO.Path.Combine(Plat.DataDir, "sessions"); } }

		public string Title
		{
			get { return this.Started.ToString("yyyy-MM-dd HH:mm") + "  " + ((this.CarName.Length > 0) ? this.CarName : Txt.T("car not recognised")) + (this.Demo ? Txt.T("  (demo)") : "") + (this.Shared ? Txt.T("  (VIN hidden)") : ""); }
		}

		// headOnly: leave the exchanges out, for lists.
		public static Session Load(string path, bool headOnly)
		{
			Session s = new Session { Path = path };
			// The session being recorded can be read too.
			using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
			using (StreamReader r = new StreamReader(f, Encoding.UTF8))
			{
				string first = r.ReadLine() ?? "";
				if (!first.StartsWith(Magic)) { throw new InvalidDataException(Txt.T("This is not a session file.")); }
				if (first.Substring(Magic.Length).Trim() != "1") { throw new InvalidDataException(Txt.T("This session was made by a newer version of the program.")); }
				Dictionary<string, object> h;
				try { h = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(r.ReadLine() ?? ""); }
				catch (Exception) { throw new InvalidDataException(Txt.T("The start of this session file is damaged.")); }
				if (h == null) { throw new InvalidDataException(Txt.T("The start of this session file is damaged.")); }
				DateTimeOffset.TryParse(Json.Str(h, "started"), CultureInfo.InvariantCulture, DateTimeStyles.None, out s.Started);
				s.App = Json.Str(h, "app");
				s.Source = Json.Str(h, "source");
				s.Demo = Json.Str(h, "demo") == "1";
				s.Shared = Json.Str(h, "shared") == "1";
				string line;
				while ((line = r.ReadLine()) != null) { s.Take(line, headOnly); }
			}
			return s;
		}

		private static bool IsHex(string s)
		{
			if (s.Length % 2 != 0) { return false; }
			foreach (char c in s) { if (!Uri.IsHexDigit(c)) { return false; } }
			return true;
		}

		private void Take(string line, bool headOnly)
		{
			if (line.Length == 0) { return; }
			string[] f = line.Split('\t');
			long ms;
			if (f.Length < 4 || !long.TryParse(f[0], out ms)) { this.Damaged++; return; }
			this.LengthMs = Math.Max(this.LengthMs, ms);
			if (f[1] == "!")
			{
				SessionNote n = new SessionNote { Ms = ms, Kind = f[2], Text = f[3] };
				this.Notes.Add(n);
				if (n.Kind == "vin") { this.Vin = n.Text; }
				if (n.Kind == "car") { string[] c = n.Text.Split(new char[] { '|' }, 2); this.CarCode = c[0]; this.CarName = (c.Length > 1) ? c[1] : ""; }
				return;
			}
			int took;
			// The last line can be cut off when the program was killed.
			if (f.Length != 6 || !int.TryParse(f[3], out took) || !IsHex(f[4]) || !IsHex(f[5]) || f[1].Length == 0) { this.Damaged++; return; }
			this.Count++;
			if (!headOnly) { this.Items.Add(new Exchange { Ms = ms, Tx = f[1], Rx = f[2], Took = took, Request = f[4], Answer = f[5] }); }
		}

		public static string Head(DateTimeOffset started, string source, bool demo, bool shared)
		{
			Dictionary<string, object> h = new Dictionary<string, object>
			{
				{ "started", started.ToString("o", CultureInfo.InvariantCulture) }, { "app", AppInfo.Name + " " + AppInfo.Version }, { "source", source }, { "demo", demo ? "1" : "0" }, { "shared", shared ? "1" : "0" }
			};
			return Magic + "1\n" + new JavaScriptSerializer().Serialize(h) + "\n";
		}

		public static string NoteLine(long ms, string kind, string text)
		{
			return ms + "\t!\t" + kind + "\t" + Regex.Replace(text ?? "", "\\s+", " ").Trim();
		}

		public void Save(string path)
		{
			StringBuilder sb = new StringBuilder(Head(this.Started, this.Source, this.Demo, this.Shared));
			int n = 0;
			foreach (Exchange e in this.Items)
			{
				while (n < this.Notes.Count && this.Notes[n].Ms <= e.Ms) { sb.Append(NoteLine(this.Notes[n].Ms, this.Notes[n].Kind, this.Notes[n].Text)).Append('\n'); n++; }
				sb.Append(e.Line()).Append('\n');
			}
			for (; n < this.Notes.Count; n++) { sb.Append(NoteLine(this.Notes[n].Ms, this.Notes[n].Kind, this.Notes[n].Text)).Append('\n'); }
			File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
		}

		// ---------------- a copy for others ----------------

		// Every VIN in it: of the car, and of units that came from another car.
		private List<string> Vins()
		{
			List<string> r = new List<string>();
			if (this.Vin.Length == 17) { r.Add(this.Vin); }
			foreach (Exchange e in this.Items)
			{
				foreach (string hex in new string[] { e.Answer, e.Request })
				{
					if (hex.Length < 34) { continue; }
					string v = CarRecognizer.VinIn(Hex.ToBytes(hex));
					// Any 17 letters and digits in a row count, so at worst something harmless is hidden too.
					if (v.Length == 17 && !r.Contains(v)) { r.Add(v); }
				}
			}
			return r;
		}

		private static string Ascii(string s)
		{
			StringBuilder sb = new StringBuilder();
			foreach (char c in s) { sb.Append(((int)c).ToString("X2")); }
			return sb.ToString();
		}

		private static string Blank(string hex, string what, string with)
		{
			for (int at = Hex.Find(hex, what); at >= 0; at = Hex.Find(hex, what)) { hex = hex.Substring(0, at) + with + hex.Substring(at + what.Length); }
			return hex;
		}

		// Hides the last eight characters of every VIN (the part that points to one car), serial numbers of units,
		// and the exchanges a PIN can be worked out from. The first nine stay, so the car is still recognised.
		public Session WithoutVin()
		{
			Session s = new Session { Started = this.Started, App = this.App, Source = this.Source, Demo = this.Demo, Shared = true, CarCode = this.CarCode, CarName = this.CarName, LengthMs = this.LengthMs };
			List<KeyValuePair<string, string>> hex = new List<KeyValuePair<string, string>>(), text = new List<KeyValuePair<string, string>>();
			foreach (string v in this.Vins())
			{
				if (v.EndsWith("00000000")) { continue; }
				// Units keep all of it, the last eight, or only the serial number.
				for (int n = 8; n >= 6; n--)
				{
					string tail = v.Substring(17 - n);
					if (tail == new string('0', n)) { continue; }
					hex.Add(new KeyValuePair<string, string>(Ascii(tail), Ascii(new string('0', n))));
					text.Add(new KeyValuePair<string, string>(tail, new string('0', n)));
				}
				string digits = v.Substring(9);
				if (Regex.IsMatch(digits, "^[0-9]{8}$")) { hex.Add(new KeyValuePair<string, string>(digits, "00000000")); }
				digits = v.Substring(11);
				if (Regex.IsMatch(digits, "^[0-9]{6}$") && digits != "000000") { hex.Add(new KeyValuePair<string, string>(digits, "000000")); }
			}
			foreach (Exchange e in this.Items)
			{
				if (e.Request.StartsWith("27")) { continue; }
				Exchange x = new Exchange { Ms = e.Ms, Tx = e.Tx, Rx = e.Rx, Took = e.Took, Request = e.Request, Answer = e.Answer };
				int serial = (x.Request == "22F18C") ? Hex.Find(x.Answer, "62F18C") : -1;
				if (serial >= 0) { x.Answer = x.Answer.Substring(0, serial + 6) + new string('0', x.Answer.Length - serial - 6); }
				foreach (KeyValuePair<string, string> h in hex) { x.Answer = Blank(x.Answer, h.Key, h.Value); x.Request = Blank(x.Request, h.Key, h.Value); }
				s.Items.Add(x);
			}
			foreach (SessionNote n in this.Notes)
			{
				string t = n.Text;
				foreach (KeyValuePair<string, string> h in text) { t = t.Replace(h.Key, h.Value); }
				// A path would show the Windows user name.
				t = Regex.Replace(t, @"[A-Za-z]:\\\S.*|/(home|Users)/\S+", "(path left out)");
				s.Notes.Add(new SessionNote { Ms = n.Ms, Kind = n.Kind, Text = t });
				if (n.Kind == "vin") { s.Vin = t; }
			}
			s.Count = s.Items.Count;
			return s;
		}
	}

	// Writes the session of this connection. The transports hand it every exchange, so nothing can be forgotten:
	// also not what the windows keep out of the log.
	internal static class Recorder
	{
		private static readonly object gate = new object();
		private static StreamWriter file;
		private static Stopwatch clock;
		private static string head = "";
		private static string folder = "";
		private static readonly List<string> waiting = new List<string>();
		private static string path = "";
		private static bool demo;

		public static string Problem = "";

		public static string CurrentPath { get { lock (gate) { return path; } } }

		public static bool On { get { lock (gate) { return clock != null; } } }

		// The file is made when the first exchange comes, so connecting without a car leaves nothing behind.
		public static void Start(string dir, string source, bool isDemo)
		{
			Stop();
			lock (gate)
			{
				folder = dir;
				demo = isDemo;
				head = Session.Head(DateTimeOffset.Now, source, isDemo, false);
				clock = Stopwatch.StartNew();
				waiting.Clear();
				path = "";
				Problem = "";
			}
		}

		public static void Stop()
		{
			lock (gate)
			{
				if (file != null) { try { file.Dispose(); } catch (IOException) { } }
				file = null;
				clock = null;
			}
		}

		public static long Now { get { lock (gate) { return (clock == null) ? 0 : clock.ElapsedMilliseconds; } } }

		// Runs one exchange of a transport and writes it down.
		public static string Pass(string tx, string rx, string request, Func<string> send)
		{
			long at = Now;
			string a = send();
			string q = (request ?? "").Replace(" ", "").ToUpperInvariant();
			if (q.Length >= 2 && q.Length % 2 == 0 && Regex.IsMatch(q, "^[0-9A-F]+$")) { Add(tx, rx, at, q, a); }
			return a;
		}

		// The Arduino firmware also prints words between the answers.
		private static string OnlyHex(string answer)
		{
			string a = (answer ?? "").Replace(" ", "").ToUpperInvariant();
			return Regex.IsMatch(a, "^([0-9A-F]{2})*$") ? a : "";
		}

		public static void Add(string tx, string rx, long at, string request, string answer)
		{
			lock (gate)
			{
				if (clock == null) { return; }
				Write(new Exchange { Ms = at, Tx = tx, Rx = rx, Took = (int)(clock.ElapsedMilliseconds - at), Request = request, Answer = OnlyHex(answer) }.Line(), true);
			}
		}

		public static void Note(string kind, string text)
		{
			lock (gate) { if (clock != null) { Write(Session.NoteLine(clock.ElapsedMilliseconds, kind, text), false); } }
		}

		private static void Write(string line, bool exchange)
		{
			try
			{
				if (file == null)
				{
					waiting.Add(line);
					if (!exchange) { return; }
					Directory.CreateDirectory(folder);
					string name = DateTime.Now.ToString("yyyyMMdd-HHmmss") + (demo ? "-demo" : "");
					path = System.IO.Path.Combine(folder, name + Session.Extension);
					for (int i = 2; File.Exists(path); i++) { path = System.IO.Path.Combine(folder, name + "-" + i + Session.Extension); }
					file = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
					file.Write(head);
					foreach (string w in waiting) { file.Write(w + "\n"); }
					waiting.Clear();
					return;
				}
				file.Write(line + "\n");
			}
			catch (Exception ex)
			{
				// A full disk must not stop the reading.
				Problem = Txt.F("The session can't be saved: {0}", ex.Message);
				if (file != null) { try { file.Dispose(); } catch (IOException) { } }
				file = null;
				clock = null;
			}
		}
	}

	// ---------------- replay ----------------

	// Answers like the car did when the session was recorded.
	internal class ReplayTransport : ITransport
	{
		private readonly Dictionary<string, List<Exchange>> by = new Dictionary<string, List<Exchange>>(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, int> next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> asked = new HashSet<string>();
		private readonly HashSet<string> uds = new HashSet<string>(), kwp = new HashSet<string>();
		private readonly bool latest;
		private string tx = "", rx = "";
		private bool open;

		public readonly Session Session;

		// Questions that aren't in the recording.
		public int Missing;

		// latest: no waiting, and always the last good answer to a question. Otherwise the answers come in the order
		// and about as fast as they did, and the last one stays.
		public ReplayTransport(Session s, bool latest)
		{
			this.Session = s;
			this.latest = latest;
			foreach (Exchange e in s.Items)
			{
				string k = Key(e.Tx, e.Rx, e.Request);
				List<Exchange> l;
				if (!this.by.TryGetValue(k, out l)) { this.by[k] = l = new List<Exchange>(); }
				l.Add(e);
				this.asked.Add(e.Address);
				if (!e.Positive) { continue; }
				string sid = e.Request.Substring(0, 2);
				if (sid == "22" || sid == "19" || e.Request == "1003") { this.uds.Add(e.Address); }
				if (sid == "21" || sid == "17" || sid == "35" || sid == "1A" || e.Request == "10C0" || e.Request == "81") { this.kwp.Add(e.Address); }
			}
		}

		private static string Key(string tx, string rx, string request) { return tx + ":" + rx + " " + request; }

		public Action<string> Log { private get; set; }

		public bool IsOpen { get { return this.open; } }

		public string Open(string p) { this.open = true; return ""; }

		public void Close() { this.open = false; }

		public void SelectEcu(string t, string r) { this.tx = t; this.rx = r; }

		public bool Asked(string address) { return this.asked.Contains(address); }

		public bool Speaks(string address, bool isUds) { return isUds ? this.uds.Contains(address) : this.kwp.Contains(address); }

		public List<string> Addresses { get { return new List<string>(this.asked); } }

		// The last good answer to this request, or null.
		public Exchange Last(string address, string request)
		{
			List<Exchange> l;
			return this.by.TryGetValue(address + " " + request, out l) ? l.FindLast(delegate(Exchange e) { return e.Positive; }) : null;
		}

		public string Send(string cmd, string[] tokens, int ms)
		{
			string c = (cmd ?? "").Replace(" ", "").ToUpperInvariant();
			string a = this.Answer(c);
			if (this.Log != null) { this.Log(c.PadRight(16) + " -> " + a); }
			return a;
		}

		private static bool NotYet(Exchange e) { return e.Answer.Length == 6 && e.Answer.StartsWith("7F") && (e.Answer.EndsWith("22") || e.Answer.EndsWith("7F") || e.Answer.EndsWith("80")); }

		private string Answer(string c)
		{
			if (c.Length < 2 || c.Length % 2 != 0 || c.StartsWith(">")) { return ""; }
			// The same rule as with a real adapter: a recording can't be written to.
			if (J2534Transport.Blocked(Hex.ToBytes(c)) != null) { return "7F" + c.Substring(0, 2) + "22"; }
			string k = Key(this.tx, this.rx, c), address = this.tx + ":" + this.rx;
			List<Exchange> l;
			if (this.by.TryGetValue(k, out l))
			{
				if (this.latest) { return (l.FindLast(delegate(Exchange e) { return e.Positive; }) ?? l[l.Count - 1]).Answer; }
				int n;
				this.next.TryGetValue(k, out n);
				// "Not in this session" while the answer came later: this program may open its session earlier.
				while (n < l.Count && NotYet(l[n]) && l.FindIndex(n, delegate(Exchange e) { return e.Positive; }) >= 0) { n++; }
				Exchange x = l[Math.Min(n, l.Count - 1)];
				if (n < l.Count) { this.next[k] = n + 1; }
				System.Threading.Thread.Sleep(Math.Max(1, Math.Min(x.Took, (x.Answer.Length > 0) ? 250 : 20)));
				return x.Answer;
			}
			// Another version of the program may open or close a session in another way than the one that recorded.
			bool u = this.uds.Contains(address), w = this.kwp.Contains(address);
			switch (c)
			{
				case "1003": return u ? "5003" : w ? "7F1012" : "";
				case "10C0": return w ? "50C0" : u ? "7F1012" : "";
				case "81": return w ? "C1EF8F" : "";
				case "1001": return u ? "5001" : "";
				case "1081": return w ? "5081" : "";
				case "82": return w ? "C2" : "";
				case "3E": case "3E00": return (u || w) ? "7E" : "";
			}
			this.Missing++;
			if (!this.latest) { System.Threading.Thread.Sleep(5); }
			return "";
		}
	}

	// ---------------- compare ----------------

	// What a session says about the car, unit by unit.
	internal static class SessionReader
	{
		public static CarPack PackOf(Session s) { return Cars.Find(s.CarCode) ?? Cars.AnyCar; }

		public static List<CarUnit> Units(Session s, CarPack pack)
		{
			ReplayTransport tr = new ReplayTransport(s, true);
			CarTalk talk = new CarTalk(tr);
			List<CarUnit> r = new List<CarUnit>();
			foreach (string a in tr.Addresses)
			{
				// Only asked for standard OBD values: that says nothing about the unit itself.
				if (s.Items.TrueForAll(delegate(Exchange e) { return e.Address != a || e.Request.StartsWith("01") || e.Request.StartsWith("09"); })) { continue; }
				CarModule m = ModuleAt(pack, a);
				bool uds = tr.Speaks(a, true);
				if (!uds && !tr.Speaks(a, false))
				{
					CarUnit no = new CarUnit { Module = m, Extra = !pack.Modules.Exists(delegate(CarModule x) { return x.Address == a; }) };
					no.Maybe = pack.At(m, false);
					// Refusals only: somebody is there.
					no.Answered = s.Items.Exists(delegate(Exchange e) { return e.Address == a && e.Answer.Length > 0; });
					no.Faults = new CarFaults { Doubt = no.Answered ? Txt.T("The module gave no list of fault codes.") : "" };
					no.Layout = new CarLayout();
					r.Add(no);
					continue;
				}
				tr.SelectEcu(a.Substring(0, a.IndexOf(':')), a.Substring(a.IndexOf(':') + 1));
				CarUnit u = talk.Identify(m, uds, pack);
				talk.ReadFaults(u, pack);
				if (u.Maybe.Count == 1)
				{
					foreach (string rec in u.Order())
					{
						if (tr.Last(a, Records.Request(rec)) == null) { continue; }
						talk.LayoutOf(u, rec);
						byte[] d = talk.Read(rec, 0);
						if (d != null) { u.Data[rec] = d; }
					}
				}
				r.Add(u);
			}
			r.Sort(delegate(CarUnit x, CarUnit y)
			{
				int i = pack.Modules.FindIndex(delegate(CarModule m) { return m.Address == x.Module.Address; }), j = pack.Modules.FindIndex(delegate(CarModule m) { return m.Address == y.Module.Address; });
				int c = ((i < 0) ? 9999 : i).CompareTo((j < 0) ? 9999 : j);
				return (c != 0) ? c : string.CompareOrdinal(x.Module.Address, y.Module.Address);
			});
			return r;
		}

		private static CarModule ModuleAt(CarPack pack, string address)
		{
			Predicate<CarModule> at = delegate(CarModule x) { return x.Address == address; };
			CarModule m = pack.Modules.Find(at);
			if (m != null) { return (m.Home != null) ? m : Ecus.AddressOf(m); }
			m = pack.Others.Find(at) ?? Ecus.Addresses.Find(at);
			if (m != null) { return m; }
			int i = address.IndexOf(':');
			m = new CarModule { Id = "AT_" + address.Replace(':', '_'), Name = Txt.F("Unit at address {0}", address.Substring(0, i)), Tx = address.Substring(0, i), Rx = address.Substring(i + 1), Other = true, SpeaksKwp = true, SpeaksUds = true };
			m.RawLayouts.Add(new CarLayout());
			return m;
		}
	}

	internal static class SessionText
	{
		// The full scan report, made from what was recorded.
		public static string Report(Session s)
		{
			CarPack pack = SessionReader.PackOf(s);
			CarIdentity id = null;
			if (s.Vin.Length == 17) { id = new CarIdentity { Vin = s.Vin, Answered = true }; CarRecognizer.Judge(id, null); if (id.Best == null || id.Best.Pack != pack) { id = null; } }
			StringBuilder sb = new StringBuilder();
			sb.AppendLine(Txt.F("Session of {0}, {1} questions{2}", s.Title, s.Items.Count, (s.Damaged > 0) ? Txt.F(", {0} damaged lines left out", s.Damaged) : ""));
			foreach (SessionNote n in s.Notes) { if (n.Kind == "note") { sb.AppendLine("  " + s.Started.AddMilliseconds(n.Ms).ToString("HH:mm:ss") + "  " + Txt.T(n.Text)); } }
			sb.AppendLine();
			sb.Append(CarReport.Car(SessionReader.Units(s, pack), true, Txt.F("from the recording, {0}", s.Source), pack, id, s.Started));
			return sb.ToString();
		}
	}

	// What changed between two sessions of a car.
	internal class SessionDiff
	{
		public List<string> Gone = new List<string>(), New = new List<string>(), Still = new List<string>(), Unsure = new List<string>();
		public List<string> Units = new List<string>(), Settings = new List<string>(), Live = new List<string>();
		public string Warning = "";
		private Session a, b;

		public static SessionDiff Of(Session x, Session y)
		{
			SessionDiff d = new SessionDiff { a = x, b = y };
			// The older one first, whichever way they were picked.
			if (x.Started > y.Started) { d.a = y; d.b = x; }
			CarPack pack = SessionReader.PackOf(d.b);
			if (pack.Any) { pack = SessionReader.PackOf(d.a); }
			if (d.a.CarCode != d.b.CarCode && d.a.CarCode.Length > 0 && d.b.CarCode.Length > 0) { d.Warning = Txt.F("These sessions are of different cars: {0} and {1}.", d.a.CarName, d.b.CarName); }
			else if (d.a.Vin.Length == 17 && d.b.Vin.Length == 17 && !d.a.Shared && !d.b.Shared && d.a.Vin != d.b.Vin) { d.Warning = Txt.T("The VINs differ: these are two cars, not one car at two times."); }
			d.Compare(SessionReader.Units(d.a, pack), SessionReader.Units(d.b, pack));
			return d;
		}

		private static string Name(CarUnit u) { return u.Unsure ? Txt.F("Unidentified unit at {0}", u.Module.Tx) : (u.Module.Kind.Length > 0 && u.Module.Home == null) ? Txt.T(u.Module.Kind) : u.Module.Name; }

		private void Compare(List<CarUnit> before, List<CarUnit> after)
		{
			foreach (CarUnit u in before)
			{
				CarUnit w = after.Find(delegate(CarUnit x) { return x.Module.Address == u.Module.Address; });
				string who = Name(u);
				if (w == null) { foreach (CarFault f in u.Faults.List) { this.Unsure.Add(Txt.F("{0}: {1} (the module wasn't asked the second time)", who, Text(f))); } continue; }
				if (u.Answered && !w.Answered) { this.Units.Add(Txt.F("{0}: answered before, doesn't answer any more", who)); }
				if (!u.Answered && w.Answered) { this.Units.Add(Txt.F("{0}: didn't answer before, answers now", Name(w))); }
				if (!u.Answered && !w.Answered) { continue; }
				if (u.Part.Length > 0 && w.Part.Length > 0 && u.Part != w.Part) { this.Units.Add(Txt.F("{0}: another module or software, part {1} became {2}", who, CarUnit.PartText(u.Part), CarUnit.PartText(w.Part))); }
				this.Codes(who, u.Faults, w.Faults);
				if (u.Answered && w.Answered) { this.Values(who, u, w); }
			}
			foreach (CarUnit w in after)
			{
				if (before.Exists(delegate(CarUnit x) { return x.Module.Address == w.Module.Address; })) { continue; }
				foreach (CarFault f in w.Faults.List) { this.Unsure.Add(Txt.F("{0}: {1} (the module wasn't asked the first time)", Name(w), Text(f))); }
			}
		}

		private static string Text(CarFault f) { return f.Number() + " " + ((f.Text.Length > 0) ? f.Text : Txt.T("(no text known)")) + ((f.Kind.Length > 0) ? " [" + Txt.T(f.Kind) + "]" : ""); }

		private void Codes(string who, CarFaults u, CarFaults w)
		{
			foreach (CarFault f in u.List)
			{
				CarFault g = w.List.Find(delegate(CarFault x) { return x.Code == f.Code; });
				if (g != null) { this.Still.Add(who + ": " + Text(g) + ((g.Kind != f.Kind) ? Txt.F(", was {0}", Txt.T(f.Kind)) : "")); }
				else if (w.Answered) { this.Gone.Add(who + ": " + Text(f)); }
				else { this.Unsure.Add(Txt.F("{0}: {1} (no list of codes the second time)", who, Text(f))); }
			}
			foreach (CarFault g in w.List)
			{
				if (u.List.Exists(delegate(CarFault x) { return x.Code == g.Code; })) { continue; }
				if (u.Answered) { this.New.Add(who + ": " + Text(g)); }
				else { this.Unsure.Add(Txt.F("{0}: {1} (no list of codes the first time)", who, Text(g))); }
			}
		}

		private void Values(string who, CarUnit u, CarUnit w)
		{
			if (u.Module != w.Module) { return; }
			foreach (KeyValuePair<string, byte[]> r in u.Data)
			{
				byte[] now;
				if (!w.Data.TryGetValue(r.Key, out now)) { continue; }
				string x = Hex.ToStr(r.Value, r.Value.Length), y = Hex.ToStr(now, now.Length);
				if (x == y) { continue; }
				MappedLayout lu, lw;
				u.Mapped.TryGetValue(r.Key, out lu);
				w.Mapped.TryGetValue(r.Key, out lw);
				List<string> to = u.Module.Moves(r.Key) ? this.Live : this.Settings;
				List<string> parts = new List<string>();
				foreach (CarValue v in u.Layout.Records[r.Key])
				{
					byte[] cu = v.Cut(r.Value, lu), cw = v.Cut(now, lw);
					if (cu == null && cw == null) { continue; }
					string tu = v.Text(cu), tw = v.Text(cw);
					if (tu != tw) { parts.Add(Txt.F("{0}: {1} became {2}", v.Name, tu, tw)); }
				}
				if (parts.Count == 0) { parts.Add(Txt.T("bytes nobody has a name for")); }
				foreach (string p in parts) { to.Add(who + ", " + p); }
				to.Add(Txt.F("    raw, record {0}: {1} became {2}", r.Key, x, y));
			}
		}

		private static void Part(StringBuilder sb, string title, List<string> l, string none)
		{
			if (l.Count == 0 && none.Length == 0) { return; }
			sb.AppendLine(title);
			if (l.Count == 0) { sb.AppendLine(none); }
			foreach (string s in l) { sb.AppendLine(s.StartsWith(" ") ? s : "- " + s); }
			sb.AppendLine();
		}

		public string Text()
		{
			StringBuilder sb = new StringBuilder();
			sb.AppendLine(Txt.T("WHAT CHANGED"));
			sb.AppendLine(Txt.F("Before: {0}", this.a.Title));
			sb.AppendLine(Txt.F("After:  {0}", this.b.Title));
			if (this.Warning.Length > 0) { sb.AppendLine(Txt.F("CAREFUL: {0}", this.Warning)); }
			sb.AppendLine();
			sb.AppendLine(Txt.F("{0} fault codes gone, {1} new, {2} still there{3}.", this.Gone.Count, this.New.Count, this.Still.Count, (this.Unsure.Count > 0) ? Txt.F(", {0} can't be compared", this.Unsure.Count) : ""));
			sb.AppendLine();
			Part(sb, Txt.T("NEW FAULT CODES"), this.New, Txt.T("None."));
			Part(sb, Txt.T("STILL THERE"), this.Still, Txt.T("None."));
			Part(sb, Txt.T("GONE"), this.Gone, Txt.T("None."));
			Part(sb, Txt.T("CAN'T BE COMPARED"), this.Unsure, "");
			Part(sb, Txt.T("MODULES"), this.Units, Txt.T("The same modules answered, with the same part numbers."));
			Part(sb, Txt.T("SETTINGS AND IDENTIFICATION"), this.Settings, Txt.T("Nothing changed in the records that were read both times."));
			Part(sb, Txt.T("LIVE VALUES (these change by themselves)"), this.Live, "");
			sb.AppendLine(Txt.T("Only what was read in both sessions is compared. Scan with \"Also read every value\" both times to compare settings."));
			return sb.ToString();
		}
	}
}
