// Checks that run without a car, an adapter and private data: run-tests.sh. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using ZoneTool;

internal static class Tests
{
	private static int good, bad;
	private static string a1;        // folder to keep the reports of all invented cars in, to look at them

	private static void Ok(bool ok, string what)
	{
		if (ok) { good++; } else { bad++; }
		if (!ok) { Console.WriteLine("FAIL " + what); }
	}

	private static void Same(object got, object want, string what) { Ok(Equals(got, want), what + ": got <" + got + ">, want <" + want + ">"); }

	// Writes down every command, so the read-only rule can be checked for all of them.
	private class Watched : ITransport
	{
		public readonly ITransport In;
		public readonly HashSet<string> Sent = new HashSet<string>();
		public Watched(ITransport t) { this.In = t; }
		public Action<string> Log { set { } }
		public bool IsOpen { get { return true; } }
		public string Open(string p) { return ""; }
		public void Close() { }
		public void SelectEcu(string t, string r) { this.In.SelectEcu(t, r); }
		public string Send(string c, string[] k, int ms) { this.Sent.Add(c); return this.In.Send(c, k, ms); }
	}

	// Answers from a list; silence for the rest.
	private class Scripted : ITransport
	{
		public readonly Dictionary<string, string> A = new Dictionary<string, string>();
		private string at = "";
		public Action<string> Log { set { } }
		public bool IsOpen { get { return true; } }
		public string Open(string p) { return ""; }
		public void Close() { }
		public void SelectEcu(string t, string r) { this.at = t; }
		public string Send(string c, string[] k, int ms) { string a; return Recorder.Pass(this.at, "", c, delegate() { return this.A.TryGetValue(this.at + " " + c, out a) ? a : ""; }); }
	}

	private static readonly HashSet<string> sent = new HashSet<string>();

	private static List<CarUnit> Scan(ITransport car, CarPack p, bool values, bool search)
	{
		Watched w = new Watched(car);
		CarReader r = new CarReader(w, p) { OpenMs = 1, PauseMs = 0 };
		r.Ask(new CarJob { WithValues = values, Search = search });
		Thread t = new Thread(r.Run);
		t.Start();
		List<CarUnit> units = new List<CarUnit>();
		DateTime until = DateTime.Now.AddSeconds(60);
		bool done = false;
		while (!done && DateTime.Now < until && !r.Ended)
		{
			foreach (CarEvent e in r.Take()) { if (e.Unit != null && e.Record == null) { units.Add(e.Unit); } done |= e.Done; }
			Thread.Sleep(2);
		}
		r.Stop();
		t.Join();
		Same(r.Reason, "", "scan of " + p.Code + " ended by itself");
		Ok(done, "scan of " + p.Code + " finishes");
		foreach (string c in w.Sent) { sent.Add(c); }
		return units;
	}

	private static int Main(string[] a)
	{
		CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
		string root = a[0], tmp = a[1];
		a1 = (a.Length > 2) ? a[2] : null;
		Cars.Load(Path.Combine(root, "packs"));
		Packs();
		Recognising();
		AllCars();
		Faults();
		Late();
		ReadOnly();
		Sessions(tmp);
		Comparing(tmp);
		Graph(tmp);
		OwnPack(tmp);
		Lists(root);
		Console.WriteLine(good + " checks passed, " + bad + " failed");
		return (bad == 0) ? 0 : 1;
	}

	private static void Packs()
	{
		Same(Cars.Problems, "", "packs load");
		Ok(Cars.All.Count > 60, "many cars");
		Ok(Ecus.All.Count > 300 && Ecus.PartCount > 20000, "many units and parts");
		Ok(!Cars.All.Exists(delegate(CarPack p) { return p.Private; }), "no private pack in the open data");
		int values = 0, codes = 0;
		foreach (CarModule m in Ecus.All)
		{
			foreach (CarLayout l in m.Layouts)
			{
				foreach (KeyValuePair<string, List<CarValue>> r in l.Records)
				{
					Ok(Records.Request(r.Key) != null && Records.Of(Records.Request(r.Key)) == r.Key, m.Id + " record " + r.Key);
					foreach (CarValue v in r.Value) { values++; if (v.Index < 0 && (v.Byte < 0 || v.Length < 1 || v.Length > 4000)) { Ok(false, m.Id + " " + r.Key + " " + v.Name + " place"); } }
				}
			}
			codes += m.Codes.Count;
		}
		Ok(values > 50000 && codes > 20000, "values " + values + ", codes " + codes);
		foreach (CarPack p in Cars.All) { Ok(p.Any || (p.Names.Count > 0 && p.Code.Length > 0 && p.Source.Length > 0), "pack " + p.Code + " is complete"); }
	}

	private static CarIdentity Judge(string vin, params string[] cars)
	{
		CarIdentity id = new CarIdentity { Vin = vin, Answered = true };
		CarRecognizer.Judge(id, (cars.Length == 0) ? null : new List<string>(cars));
		return id;
	}

	private static void Recognising()
	{
		Same(CarRecognizer.VinIn(Encoding.ASCII.GetBytes("\u0001VF3XXYYYY00012345\0")), "VF3XXYYYY00012345", "VIN between other bytes");
		Same(CarRecognizer.VinIn(new byte[17]), "", "no VIN in zeros");
		Same(CarRecognizer.VinIn(Encoding.ASCII.GetBytes("00000000000000000")), "", "an empty VIN is no VIN");
		Same(CarRecognizer.VinIn(null), "", "no answer, no VIN");
		Same(Judge("").Best, null, "nothing known, no guess");
		Ok(Judge("VF3XSXXXX00012345").Best.Pack.Name.StartsWith("Peugeot ") && Judge("VF7XSXXXX00012345").Best.Pack.Name.StartsWith("Citro"), "the name is the one of the make in the VIN");
		Same(Judge("WBA00000000012345").Best, null, "another make isn't taken for a PSA car");
		CarIdentity none = CarRecognizer.Read(new Scripted());
		Ok(!none.Answered && none.Best == null && none.Text().Contains("doesn't answer"), "silent car");
		// A car that keeps its VIN in the engine only, and one that only speaks OBD.
		Scripted s = new Scripted();
		s.A["6A8 81"] = "C1EF8F";
		s.A["6A8 1A90"] = "5A90" + Ascii("VF3XXYYYY00012345");
		CarIdentity e = CarRecognizer.Read(s);
		Ok(e.Vin == "VF3XXYYYY00012345" && e.VinFrom == "engine", "VIN from the engine");
		s = new Scripted();
		s.A["7E0 1003"] = "7F1012";
		s.A["7E0 0902"] = "490201" + Ascii("VF3XXYYYY00012345");
		Same(CarRecognizer.Read(s).Vin, "VF3XXYYYY00012345", "VIN over OBD");
	}

	private static string Ascii(string s) { return Hex.ToStr(Encoding.ASCII.GetBytes(s), s.Length); }

	// Every pack: an invented car of it is recognised, scanned and reported.
	private static void AllCars()
	{
		int right = 0, all = 0, identified = 0, units = 0;
		foreach (CarPack p in Cars.All)
		{
			if (p.Any) { continue; }
			all++;
			DemoCar car = new DemoCar(p);
			Watched w = new Watched(car);
			CarIdentity id = CarRecognizer.Read(w);
			foreach (string c in w.Sent) { sent.Add(c); }
			Same(id.Vin, car.Vin, p.Code + " VIN");
			bool ok = id.Guesses.Exists(delegate(CarGuess g) { return g.Pack == p; });
			if (ok) { right++; } else { Console.WriteLine("     not recognised: " + p.Code + " " + p.Name + " (" + car.Vin + ")"); }
			List<CarUnit> u = Scan(car, p, all % 10 == 1, all % 10 == 1);
			Ok(p.Modules.Count == 0 || u.Exists(delegate(CarUnit x) { return x.Answered; }), p.Code + " somebody answers");
			foreach (CarUnit x in u)
			{
				if (!x.Answered) { continue; }
				units++;
				if (x.Known) { identified++; } else { Ok(x.Part.Length == 0 || Ecus.ByPart(x.Part).Count == 0, p.Code + " " + x.Module.Name + " has a known part number, " + x.Part); }
				Ok(x.Faults != null && x.Faults.Answered, p.Code + " " + x.Module.Name + " gives fault codes");
				foreach (KeyValuePair<string, byte[]> r in x.Data)
				{
					MappedLayout lay;
					x.Mapped.TryGetValue(r.Key, out lay);
					foreach (CarValue v in x.Layout.Records[r.Key]) { byte[] c = v.Cut(r.Value, lay); string t = v.Text(c); double? y = v.Point(c); if (t == null || (y != null && double.IsInfinity(y.Value))) { Ok(false, p.Code + " " + v.Name); } }
				}
			}
			string rep = CarReport.Car(u, true, "test", p, id);
			if (a1 != null) { File.WriteAllText(Path.Combine(a1, p.Code + ".txt"), rep); }
			Ok(rep.IndexOf(p.Name, StringComparison.OrdinalIgnoreCase) >= 0 && rep.Contains("IN SHORT") && rep.Contains("WHAT THIS CAN'T TELL") && !rep.Contains("{0}"), p.Code + " report");
		}
		Console.WriteLine("     " + right + " of " + all + " cars recognised by VIN, " + identified + " of " + units + " units by part number");
		Ok(right * 10 >= all * 7, "most cars are recognised by their VIN");
		Ok(identified * 2 > units, "units are identified by their part number");
		// Without a car picked, the part numbers point to it.
		CarPack found;
		DemoCar t9 = new DemoCar(Cars.Find("T9"));
		List<CarUnit> any = Scan(t9, Cars.AnyCar, false, true);
		Ok(any.FindAll(delegate(CarUnit x) { return x.Known; }).Count >= 5, "scan without a pack identifies units");
		string s = CarRecognizer.FromParts(any, out found);
		Console.WriteLine("     from parts: " + s);
		Ok(found == null || found.Code == "T9", "part numbers don't point to a wrong car");
		string empty = CarReport.Car(Scan(new Scripted(), Cars.Find("T9"), false, false), true, "test", Cars.Find("T9"), null);
		Ok(empty.Contains("DID NOT ANSWER"), "report of a silent car");
	}

	private static void Faults()
	{
		CarPack p = Cars.Find("T9");
		CarModule cmm = p.Modules.Find(delegate(CarModule m) { return m.Node == "CMM" && m.SpeaksUds; });
		CarFaults f = p.ReadFaults(new List<CarModule> { cmm }, "5902FF" + "01171308" + "C0018704");
		Same(f.List.Count, 2, "two UDS codes");
		Same(f.List[0].Number(), "P0117-13", "UDS code number");
		Same(f.List[1].Number(), "U0001-87", "UDS network code");
		Ok(f.List[0].Kind != "" && f.List[1].Kind == "pending", "kinds: " + f.List[0].Kind + ", " + f.List[1].Kind);
		Ok(p.ReadFaults(new List<CarModule> { cmm }, "5902FF").Answered, "no codes is an answer");
		Ok(!p.ReadFaults(new List<CarModule> { cmm }, "7F1911").Answered, "a refusal is no answer");
		Ok(!p.ReadFaults(new List<CarModule> { cmm }, "").Answered, "silence is no answer");
		Same(CarPack.Standard("0117"), "P0117", "P code");
		Same(CarPack.Standard("5234"), "C1234", "C code");
		Same(CarPack.Standard("9234"), "B1234", "B code");
		Same(CarPack.Standard("D234"), "U1234", "U code");
	}

	private static bool Fits(string q, string a) { return J2534Transport.Answers(Hex.ToBytes(q), Hex.ToBytes(a)); }

	private static void Late()
	{
		Ok(Fits("2180", "618096"), "right answer");
		Ok(!Fits("2180", "61C010"), "answer about another record");
		Ok(!Fits("2180", "7E"), "late keep-alive answer");
		Ok(Fits("2180", "7F2112"), "refusal");
		Ok(!Fits("2180", "7F1012"), "refusal of another question");
		Ok(Fits("22F190", "62F19056"), "UDS answer");
		Ok(!Fits("22F190", "62F08096"), "UDS answer about another record");
		Ok(Fits("81", "C1EF8F") && Fits("10C0", "50C0") && Fits("17FF00", "5700") && Fits("19020C", "5902FF") && Fits("0100", "4100BE"), "sessions, faults, OBD");
		Ok(Fits("35A000000111", "75A0800001"), "BSI table page");
		Ok(!Fits("2180", ""), "nothing");
	}

	private static void ReadOnly()
	{
		foreach (string c in sent) { string why = J2534Transport.Blocked(Hex.ToBytes(c)); Ok(why == null, "the program itself never sends " + c + " (" + why + ")"); }
		foreach (string c in new string[] { "2E0100", "3B80", "2701", "14FF00", "14FFFFFF", "3101FF00", "2F01", "30", "1101", "34", "36", "37", "3D", "28", "85", "1002", "1085", "04", "08", "A0" })
		{
			Ok(J2534Transport.Blocked(Hex.ToBytes(c)) != null, c + " is blocked");
		}
		Console.WriteLine("     " + sent.Count + " different commands were sent, all reads");
	}

	private static Session Record(string dir, ITransport car, CarPack p, string vin, bool values)
	{
		Recorder.Start(dir, "test", true);
		CarIdentity id = CarRecognizer.Read(car);
		Recorder.Note("vin", vin ?? id.Vin);
		Recorder.Note("car", p.Code + "|" + p.Name);
		Scan(car, p, values, false);
		string path = Recorder.CurrentPath;
		// It can be read while it is still being written.
		Ok(Session.Load(path, true).Count > 0, "a session can be read while it is recorded");
		Recorder.Stop();
		Same(Recorder.Problem, "", "recorder");
		return Session.Load(path, false);
	}

	private static string Units(List<CarUnit> l)
	{
		StringBuilder sb = new StringBuilder();
		foreach (CarUnit u in l) { sb.Append(u.Module.Address + " " + u.Answered + " " + (u.Answered ? u.Module.Id + " " + u.Part + " " + u.FaultsRaw : "") + "\n"); }
		return sb.ToString();
	}

	private static void Sessions(string tmp)
	{
		foreach (string code in new string[] { "T9", "A7", "T7", "B7" })
		{
			CarPack p = Cars.Find(code);
			if (p == null) { Ok(false, "pack " + code); continue; }
			string dir = Path.Combine(tmp, "sessions-" + code);
			long clock = 1000;
			DemoCar car = new DemoCar(p, delegate() { return clock; });
			Session s = Record(dir, car, p, null, true);
			Ok(s.CarCode == code && s.Vin == car.Vin && s.Damaged == 0 && s.Demo && s.Items.Count > 20, code + " session head");
			long ms = -1;
			foreach (Exchange e in s.Items) { if (e.Ms < ms) { Ok(false, "times go up"); break; } ms = e.Ms; }
			// Replaying gives the same scan as the car did.
			List<CarUnit> live = Scan(car, p, true, false), again = Scan(new ReplayTransport(s, true), p, true, false);
			Same(Units(again), Units(live), code + " replay gives the same units and codes");
			ReplayTransport rt = new ReplayTransport(s, true);
			CarIdentity id = CarRecognizer.Read(rt);
			Same(id.Vin, car.Vin, code + " replay is recognised");
			// Decoded from the file alone.
			List<CarUnit> read = SessionReader.Units(s, p);
			foreach (CarUnit u in live)
			{
				CarUnit r = read.Find(delegate(CarUnit x) { return x.Module.Address == u.Module.Address; });
				Ok(r != null && r.Answered == u.Answered && r.Part == u.Part && r.FaultsRaw == u.FaultsRaw && r.Data.Count == u.Data.Count, code + " " + u.Module.Name + " from the file: " + ((r == null) ? "missing" : r.Data.Count + " of " + u.Data.Count));
			}
			Ok(SessionText.Report(s).Contains(p.Name), code + " report of a session");
			// The copy for others.
			Session c = s.WithoutVin();
			string copy = Path.Combine(dir, "copy.omsession");
			c.Save(copy);
			string text = File.ReadAllText(copy), tail = car.Vin.Substring(9);
			Ok(!text.Contains(car.Vin) && !text.Contains(tail) && !text.Contains(Ascii(tail)) && !text.Contains(Ascii(tail.Substring(2))), code + " VIN is gone from the copy");
			c = Session.Load(copy, false);
			Ok(c.Shared && c.Items.Count == s.Items.Count && c.Vin.StartsWith(car.Vin.Substring(0, 9)), code + " copy keeps the rest");
			Same(Units(SessionReader.Units(c, p)), Units(read), code + " copy decodes the same");
			Same(SessionDiff.Of(s, c).Warning, "", "a copy is the same car");
		}
		// VINs of other cars, serial numbers and PIN material.
		Session sx = new Session();
		sx.Vin = "VF3XXYYYY00012345";
		sx.Items.Add(new Exchange { Tx = "752", Rx = "652", Request = "2190", Answer = "6190" + Ascii("VF7ZZWWWW9W678901") + Ascii("9W678901") });
		sx.Items.Add(new Exchange { Tx = "752", Rx = "652", Request = "2191", Answer = "61910001234500" + Ascii("012345") });
		sx.Items.Add(new Exchange { Tx = "752", Rx = "652", Request = "22F18C", Answer = "62F18C0102030405" });
		sx.Items.Add(new Exchange { Tx = "752", Rx = "652", Request = "2703", Answer = "670311223344" });
		sx.Notes.Add(new SessionNote { Kind = "note", Text = "Saved C:\\Users\\somebody\\x.txt for VF3XXYYYY00012345" });
		string m = Path.Combine(tmp, "mask.omsession");
		sx.WithoutVin().Save(m);
		string t = File.ReadAllText(m);
		Ok(!t.Contains(Ascii("9W678901")) && !t.Contains(Ascii("678901")), "VIN of another car is hidden");
		Ok(!t.Contains("012345") && !t.Contains(Ascii("012345")), "serial number kept as digits is hidden");
		Ok(!t.Contains("0102030405") && !t.Contains("11223344") && !t.Contains("somebody"), "unit serial number, PIN exchange and user name are hidden");
		// Damaged and foreign files.
		string d = Path.Combine(tmp, "damaged.omsession");
		File.WriteAllText(d, Session.Head(DateTimeOffset.Now, "test", false, false) + "5\t752\t652\t10\t2180\t6180\n12\t752\t652\t1\t21");
		Session y = Session.Load(d, false);
		Ok(y.Items.Count == 1 && y.Damaged == 1, "a cut-off last line is left out");
		File.WriteAllText(d, "something else");
		bool refused = false;
		try { Session.Load(d, false); } catch (InvalidDataException) { refused = true; }
		Ok(refused, "another file is refused");
		ReplayTransport w = new ReplayTransport(y, true);
		w.SelectEcu("752", "652");
		Ok(w.Send("2E0100", null, 10).StartsWith("7F2E"), "a recording can't be written to");
		// Asked before its session was open when it was recorded, answered later: the replay gives the answer.
		Session early = new Session();
		early.Items.Add(new Exchange { Tx = "752", Rx = "652", Request = "21B0", Answer = "7F2122" });
		early.Items.Add(new Exchange { Tx = "752", Rx = "652", Request = "10C0", Answer = "50C0" });
		early.Items.Add(new Exchange { Tx = "752", Rx = "652", Request = "21B0", Answer = "61B0" + Ascii("VF3XXYYYY00012345") });
		Same(CarRecognizer.Read(new ReplayTransport(early, false)).Vin, "VF3XXYYYY00012345", "refusal without a session doesn't hide the later answer");
		// A full disk or missing folder must not stop the reading.
		File.WriteAllText(Path.Combine(tmp, "file"), "");
		Recorder.Start(Path.Combine(tmp, "file", "sub"), "test", true);
		Recorder.Add("752", "652", 0, "2180", "6180");
		Ok(Recorder.Problem.Length > 0 && !Recorder.On, "a session that can't be saved is reported");
	}

	private static void Comparing(string tmp)
	{
		CarPack p = Cars.Find("T9");
		string dir = Path.Combine(tmp, "compare");
		Session a = Record(dir, new DemoCar(p, delegate() { return 1000; }), p, null, true);
		string text = SessionDiff.Of(a, a).Text();
		Ok(text.Contains("0 fault codes gone, 0 new"), "no change between a session and itself");
		// The engine was repaired, the brakes got a new code, one unit has gone silent.
		Session b = Session.Load(a.Path, false);
		b.Started = a.Started.AddDays(1);
		string engine = null, silent = null;
		foreach (Exchange e in b.Items)
		{
			if (e.Request != "19020C" && e.Request != "17FF00") { continue; }
			CarModule m = p.Modules.Find(delegate(CarModule x) { return x.Address == e.Address; });
			if (m == null) { continue; }
			if (m.Node == "CMM" && e.Answer.StartsWith("5902FF") && e.Answer.Length > 6) { e.Answer = "5902FF"; engine = m.Kind; }
			else if (m.Node == "ABS" && e.Answer.StartsWith("5902FF")) { e.Answer += "56781109"; }
			else if (m.Node == "RAD") { silent = e.Address; }
		}
		foreach (Exchange e in b.Items) { if (e.Address == silent) { e.Answer = ""; } }
		SessionDiff d = SessionDiff.Of(b, a);
		Ok(engine != null && d.Gone.Count == 1, "repaired code is gone: " + d.Gone.Count);
		Ok(d.New.Count == 1 && d.New[0].Contains("C1678-11"), "new code: " + string.Join(";", d.New.ToArray()));
		Ok(silent != null && d.Units.Exists(delegate(string s) { return s.Contains("doesn't answer any more"); }), "silent unit is named");
		Ok(d.Text().Contains("raw") == (d.Settings.Count + d.Live.Count > 0), "raw bytes beside changes");
		b.Vin = "VR3XXYYYY00054321";
		Ok(SessionDiff.Of(a, b).Warning.Contains("two cars"), "different cars are noticed");
	}

	private static List<GraphEvent> Watch(ITransport car, CarPack p, CarModule m, Func<CarUnit, List<string>> choose, int ms)
	{
		GraphReader r = new GraphReader(car, p) { PauseMs = 1 };
		r.Look(m);
		Thread t = new Thread(r.Run);
		t.Start();
		List<GraphEvent> all = new List<GraphEvent>();
		DateTime until = DateTime.Now.AddMilliseconds(ms);
		while (DateTime.Now < until)
		{
			foreach (GraphEvent e in r.Take())
			{
				all.Add(e);
				if (e.Unit == null || e.Record != null) { continue; }
				List<KeyValuePair<CarModule, string>> plan = new List<KeyValuePair<CarModule, string>>();
				foreach (string rec in choose(e.Unit)) { plan.Add(new KeyValuePair<CarModule, string>(m, rec)); }
				r.Watch(plan);
			}
			Thread.Sleep(5);
		}
		r.Stop();
		t.Join();
		Same(r.Reason, "", "graph reader ended by itself");
		return all;
	}

	private static void Graph(string tmp)
	{
		Watched w = new Watched(new DemoCar(Cars.Find("T9")));
		List<GraphEvent> ev = Watch(w, Cars.Find("T9"), Obd.Module, delegate(CarUnit u) { return new List<string> { "01:0C", "01:42" }; }, 600);
		foreach (string c in w.Sent) { Ok(J2534Transport.Blocked(Hex.ToBytes(c)) == null, "graphs only read: " + c); }
		GraphEvent who = ev.Find(delegate(GraphEvent e) { return e.Unit != null && e.Record == null; });
		Ok(who != null && who.Unit.Layout.Order.Count == Obd.Module.Default.Order.Count, "the engine says which OBD values it has");
		GraphSeries rpm = new GraphSeries { Address = "7E0:7E8", Record = "01:0C", Who = "OBD", Value = Obd.Module.Default.Records["01:0C"][0] };
		foreach (GraphEvent e in ev) { if (e.Record == "01:0C") { rpm.Add(e.At, e.Data, e.Layout); } }
		Ok(rpm.Points.Count > 10 && rpm.Points.TrueForAll(delegate(GraphPoint x) { return x.Y > 700 && x.Y < 1000; }), "engine speed is read again and again: " + rpm.Points.Count);
		// The values people look for are in the list without ticking "also settings".
		foreach (string c in new string[] { "A7", "T7", "A0", "T9" })
		{
			CarModule b = Cars.Find(c).Modules.Find(delegate(CarModule m) { return m.Node == "BSI"; });
			List<string> names = new List<string>();
			foreach (string r in b.Default.Order) { if (b.Moves(r)) { foreach (CarValue v in b.Default.Records[r]) { names.Add(v.Name.ToLowerInvariant()); } } }
			Ok(names.Count > 100 && names.Exists(delegate(string s) { return s.Contains("door"); }) && names.Exists(delegate(string s) { return s.Contains("batter") || s.Contains("voltage"); }), c + " BSI has live doors and battery: " + names.Count);
		}
		// Known numbers.
		DateTime t0 = new DateTime(2026, 1, 2, 3, 4, 5);
		GraphSeries g = new GraphSeries { Record = "01:0C", Who = "OBD", Value = rpm.Value }, lamp = new GraphSeries { Record = "01:01", Who = "OBD", Value = Obd.Module.Default.Records["01:01"][0] };
		g.Add(t0, new byte[] { 0x0D, 0x9A }, null);
		g.Add(t0.AddSeconds(1), null, null);
		lamp.Add(t0, new byte[] { 0x81, 0, 0, 0 }, null);
		Same(g.Points[0].Y, 870.5, "engine speed from its bytes");
		Ok(double.IsNaN(g.Points[1].Y) && g.Text(g.Points[1]) == "no answer", "no answer is a gap");
		string csv = GraphFile.Csv(new List<GraphSeries> { g, lamp }, CultureInfo.InvariantCulture);
		string[] lines = csv.Split(new string[] { "\r\n" }, StringSplitOptions.None);
		Same(lines[1], "2026-01-02 03:04:05.000,870.5,0x0D9A,On,0x01", "CSV line");
		Same(lines[2], "2026-01-02 03:04:06.000,,,,", "CSV line without an answer");
		Ok(GraphFile.Csv(new List<GraphSeries> { g }, new CultureInfo("de-DE")).Contains("870,5;0x0D9A"), "CSV for a PC with decimal commas");
		using (Bitmap b = new Bitmap(900, 300))
		using (Graphics gr = Graphics.FromImage(b))
		using (Font f = new Font("DejaVu Sans", 9f))
		{
			GraphPainter p = new GraphPainter { Back = Color.Black, Lane = Color.FromArgb(10, 10, 10), Grid = Color.Gray, Ink = Color.White, Sub = Color.Silver, Line = Color.Cyan, Font = f, Bold = f };
			p.Draw(gr, new Rectangle(0, 0, 900, 300), new List<GraphSeries> { rpm, lamp }, rpm.Points[0].At, rpm.Points[rpm.Points.Count - 1].At, rpm.Points[5].At);
			p.Draw(gr, new Rectangle(0, 0, 900, 300), new List<GraphSeries> { g, lamp }, t0.AddDays(-1), t0.AddDays(1), null);
			p.Draw(gr, new Rectangle(0, 0, 30, 10), new List<GraphSeries> { g }, t0, t0, null);
			Ok(true, "drawing");
		}
		// Live records of an ordinary unit.
		CarPack t9 = Cars.Find("T9");
		CarModule bsi = t9.PickList().Find(delegate(CarModule m) { return m.Node == "BSI"; });
		int n = 0;
		ev = Watch(new DemoCar(t9), t9, bsi, delegate(CarUnit u) { return u.Order().FindAll(delegate(string r) { return u.Module.Moves(r) && n++ < 3; }); }, 500);
		Ok(ev.FindAll(delegate(GraphEvent e) { return e.Data != null; }).Count > 10, "live records of the BSI: " + n);
	}

	// The one-file pack format of PACKS.md.
	private static void OwnPack(string tmp)
	{
		string dir = Path.Combine(tmp, "own");
		Directory.CreateDirectory(Path.Combine(dir, "private"));
		File.Copy("tests/example-pack.json", Path.Combine(dir, "private", "example.json"), true);
		File.WriteAllText(Path.Combine(dir, "broken.json"), "{ not json");
		int before = Cars.All.Count;
		Cars.Load("packs", dir);
		Ok(Cars.Problems.Contains("broken.json"), "a broken pack is reported: " + Cars.Problems);
		Same(Cars.All.Count, before + 1, "and the others still load");
		CarPack p = Cars.Find("EXAMPLE");
		Ok(p != null && p.Private && p.Modules.Count == 2, "own pack loads");
		if (p == null) { return; }
		Scripted s = new Scripted();
		s.A["752 10C0"] = "50C0"; s.A["752 21B0"] = "61B0" + Ascii("VF3ZZABCD00012345"); s.A["752 1081"] = "5081";
		s.A["752 2180"] = "61809664180580000000000000000000"; s.A["752 17FF00"] = "57019234"; s.A["752 21A0"] = "61A08C01";
		CarIdentity id = CarRecognizer.Read(s);
		Ok(id.Best != null && id.Best.Pack == p && id.Certainty == "certain", "own pack is recognised by its VIN pattern: " + id.Text());
		List<CarUnit> u = Scan(s, p, true, false);
		CarUnit bsi = u.Find(delegate(CarUnit x) { return x.Answered; });
		Ok(bsi != null && bsi.Known && bsi.Part == "9664180580", "part number: " + ((bsi == null) ? "" : bsi.Part));
		if (bsi == null) { return; }
		Same(bsi.Layout.Records["A0"][0].Text(bsi.Layout.Records["A0"][0].Cut(bsi.Data["A0"], null)), "14.0 V", "value of the own pack");
		Same(bsi.Layout.Records["A0"][1].Text(bsi.Layout.Records["A0"][1].Cut(bsi.Data["A0"], null)), "Open", "state of the own pack");
		Same(bsi.Faults.List[0].Text, "Example fault", "fault text of the own pack");
	}

	// The list in the main window.
	private static void Lists(string root)
	{
		Data.Load(Path.Combine(root, "zones.json"));
		int basic = Data.Modules.Count;
		foreach (CarPack p in Cars.All)
		{
			List<Module> l = MainList.For(Data.Modules, p);
			HashSet<string> names = new HashSet<string>();
			foreach (Module m in l) { if (!names.Add(m.Name)) { Ok(false, p.Code + " has " + m.Name + " twice"); } }
			Ok(l.Count >= basic - 60 && l.Count > 0, p.Code + " list has " + l.Count);
			Same(MainList.For(l, p).Count, l.Count, p.Code + " list can be made again");
		}
	}
}
