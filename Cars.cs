// All known cars and control units: loads the packs (CarPack.cs) and finds out which car is connected.
// No user interface here. C# 5 / .NET 4. GPL-3.0.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ZoneTool
{
	// Open data: every control unit, by address and by part number.
	internal static class Ecus
	{
		internal class Part { public int Unit; public string[] Cars; }

		public static List<CarModule> All = new List<CarModule>();

		// One unit for each address, for when nobody knows what sits there.
		public static List<CarModule> Addresses = new List<CarModule>();
		private static Dictionary<string, List<Part>> parts = new Dictionary<string, List<Part>>(StringComparer.OrdinalIgnoreCase);
		private static readonly Dictionary<string, List<PartPlace>> formsAt = new Dictionary<string, List<PartPlace>>();

		public static void Clear()
		{
			All = new List<CarModule>();
			Addresses = new List<CarModule>();
			parts = new Dictionary<string, List<Part>>(StringComparer.OrdinalIgnoreCase);
			formsAt.Clear();
		}

		public static void Load(string dir)
		{
			Clear();
			Dictionary<string, object> root = Json.File(Path.Combine(dir, "index.json"));
			List<PartPlace> forms = new List<PartPlace>();
			foreach (IList f in (IList)root["forms"]) { forms.Add(new PartPlace { Record = (string)f[0], At = Convert.ToInt32(f[1]), Length = Convert.ToInt32(f[2]) }); }
			foreach (Dictionary<string, object> e in (IList)root["ecus"])
			{
				string file = Path.Combine(Path.Combine(dir, "ecus"), Json.Str(e, "i") + ".json");
				string kind = Json.Str(e, "t"), model = Json.Str(e, "m").Replace('_', ' ');
				CarModule m = new CarModule
				{
					Id = Json.Str(e, "i"), Node = Json.Str(e, "n"), Kind = kind, Tx = Json.Str(e, "x"), Rx = Json.Str(e, "r"),
					Name = kind + ", " + Json.Str(e, "n") + ((model == Json.Str(e, "n")) ? "" : Txt.F(" type {0}", model))
				};
				foreach (object p in (IList)e["p"]) { if ((string)p == "UDS") { m.SpeaksUds = true; } else { m.SpeaksKwp = true; } }
				if (e.ContainsKey("f")) { m.Form = forms[Json.Int(e, "f", 0)]; }
				SetOpen(m);
				m.Loader = delegate(CarModule x) { Fill(x, file); };
				All.Add(m);
			}
			Dictionary<string, List<CarModule>> by = new Dictionary<string, List<CarModule>>();
			foreach (CarModule m in All)
			{
				if (!by.ContainsKey(m.Address)) { by[m.Address] = new List<CarModule>(); }
				by[m.Address].Add(m);
			}
			foreach (KeyValuePair<string, List<CarModule>> a in by) { Addresses.Add(Joined(a.Value)); }
			foreach (Dictionary<string, object> e in (IList)root["addresses"])
			{
				CarModule m = new CarModule { Id = Json.Str(e, "n"), Node = Json.Str(e, "n"), Kind = Json.Str(e, "t"), Name = Json.Str(e, "t") + ", " + Json.Str(e, "n"), Tx = Json.Str(e, "x"), Rx = Json.Str(e, "r"), Other = true, SpeaksKwp = true, SpeaksUds = true };
				SetOpen(m);
				m.RawLayouts.Add(new CarLayout());
				Addresses.Add(m);
			}
			Addresses.Sort(delegate(CarModule x, CarModule y)
			{
				int c = Cars.Rank(x.Node).CompareTo(Cars.Rank(y.Node));
				return (c != 0) ? c : string.CompareOrdinal(x.Address, y.Address);
			});
			foreach (string line in File.ReadAllLines(Path.Combine(dir, "parts.txt")))
			{
				string[] f = line.Split('\t');
				if (f.Length < 3) { continue; }
				List<Part> l;
				if (!parts.TryGetValue(f[0], out l)) { parts[f[0]] = l = new List<Part>(1); }
				l.Add(new Part { Unit = int.Parse(f[1]), Cars = f[2].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries) });
			}
		}

		// Engine side units open with 81, body units with 10C0; newer ones with 1003.
		private static void SetOpen(CarModule m)
		{
			bool drive = string.CompareOrdinal(m.Tx, "6A8") >= 0 && string.CompareOrdinal(m.Tx, "6BF") <= 0;
			if (m.SpeaksUds) { m.Open.Add("1003"); }
			if (!m.SpeaksKwp) { return; }
			m.Open.Add(drive ? "81" : "10C0");
			m.Open.Add(drive ? "10C0" : "81");
		}

		private static CarModule Joined(List<CarModule> l)
		{
			CarModule f = l[0];
			List<string> kinds = new List<string>(), nodes = new List<string>();
			CarModule r = new CarModule { Tx = f.Tx, Rx = f.Rx, Other = true };
			foreach (CarModule m in l)
			{
				string k = m.Kind.TrimEnd('s');
				if (!nodes.Contains(m.Node)) { nodes.Add(m.Node); if (!kinds.Contains(k)) { kinds.Add(k); } }
				r.SpeaksUds |= m.SpeaksUds;
				r.SpeaksKwp |= m.SpeaksKwp;
				// The kind most of them are.
				if (l.FindAll(delegate(CarModule x) { return x.Node == m.Node; }).Count > l.FindAll(delegate(CarModule x) { return x.Node == f.Node; }).Count) { f = m; }
			}
			r.Node = f.Node;
			r.Kind = f.Kind;
			r.Id = "AT_" + f.Tx + "_" + f.Rx;
			if (kinds.Count > 3) { kinds.RemoveRange(3, kinds.Count - 3); kinds.Add("..."); }
			r.Name = string.Join(" or ", kinds.ToArray()) + ", " + string.Join("/", nodes.ToArray());
			SetOpen(r);
			r.RawLayouts.Add(new CarLayout());
			return r;
		}

		public static CarModule AddressOf(CarModule m) { return Addresses.Find(delegate(CarModule x) { return x.Address == m.Address; }) ?? m; }

		// Addresses built the way PSA does it. The others belong to a few cars developed with other makers.
		public static bool Usual(CarModule m)
		{
			int t = Convert.ToInt32(m.Tx, 16), r = Convert.ToInt32(m.Rx, 16);
			return (t >= 0x738 && t < 0x780 && r == t - 0x100) || (t >= 0x6A0 && t < 0x700 && (r == t - 0x20 || r == t - 0xC0));
		}

		// Where units at this address keep their part number, most common first.
		public static List<PartPlace> FormsAt(string address, bool uds)
		{
			string key = address + uds;
			List<PartPlace> r;
			lock (formsAt)
			{
				if (formsAt.TryGetValue(key, out r)) { return r; }
				Dictionary<PartPlace, int> n = new Dictionary<PartPlace, int>();
				foreach (CarModule m in All)
				{
					if (m.Address != address || m.Form == null || m.Form.Uds != uds) { continue; }
					n[m.Form] = (n.ContainsKey(m.Form) ? n[m.Form] : 0) + 1;
				}
				r = new List<PartPlace>(n.Keys);
				r.Sort(delegate(PartPlace a, PartPlace b) { return n[b].CompareTo(n[a]); });
				formsAt[key] = r;
				return r;
			}
		}

		public static List<Part> ByPart(string part)
		{
			List<Part> l;
			return (part.Length > 0 && parts.TryGetValue(part, out l)) ? l : new List<Part>();
		}

		// A part number of this unit used in this car, for the invented cars; "" when there is none.
		public static string PartFor(CarModule m, string car)
		{
			int n = All.IndexOf(m);
			string best = "";
			foreach (KeyValuePair<string, List<Part>> e in parts)
			{
				Predicate<Part> used = delegate(Part x) { return Array.IndexOf(x.Cars, car) >= 0; };
				if (!e.Value.Exists(delegate(Part x) { return x.Unit == n && used(x); })) { continue; }
				// Also used for another type at this address: it wouldn't say which one it is.
				if (e.Value.Exists(delegate(Part x) { return x.Unit != n && used(x) && All[x.Unit].Address == m.Address; })) { continue; }
				if (string.CompareOrdinal(e.Key, best) > 0) { best = e.Key; }
			}
			return best;
		}

		public static int PartCount { get { return parts.Count; } }

		private static void Fill(CarModule m, string file)
		{
			Dictionary<string, object> root = Json.File(file);
			List<List<KeyValuePair<long, string>>> sets = Json.Sets(root);
			List<List<CarValue>> recs = new List<List<CarValue>>();
			foreach (IList l in (IList)root["recs"]) { recs.Add(Json.Values(l, sets)); }
			foreach (Dictionary<string, object> v in (IList)root["var"])
			{
				CarLayout l = new CarLayout { Name = Json.Str(v, "name") };
				foreach (object p in (IList)v["parts"]) { l.Parts.Add((string)p); }
				foreach (KeyValuePair<string, object> r in (Dictionary<string, object>)v["use"]) { l.Records[r.Key] = recs[Convert.ToInt32(r.Value)]; }
				l.Order.AddRange(l.Records.Keys);
				l.Order.Sort(StringComparer.Ordinal);
				m.RawLayouts.Add(l);
			}
			foreach (object o in (IList)root["live"]) { m.Live.Add((string)o); }
			m.RecordNames = Json.Texts(root, "names");
			m.FailureTypes = Json.Texts(root, "ft");
			List<Dictionary<string, object>> fts = new List<Dictionary<string, object>>();
			if (root.ContainsKey("fts")) { foreach (Dictionary<string, object> t in (IList)root["fts"]) { fts.Add(t); } }
			foreach (KeyValuePair<string, object> c in (Dictionary<string, object>)root["codes"])
			{
				IList with = c.Value as IList;
				m.RawCodes[c.Key] = (with == null) ? (string)c.Value : (string)with[0];
				if (with == null || c.Key.Length != 4) { continue; }
				foreach (KeyValuePair<string, object> t in fts[Convert.ToInt32(with[1])]) { m.FailureTypes[c.Key + "/" + t.Key] = (string)t.Value; }
			}
		}

		// The last two digits of a six-digit code, as ISO 15031-6 / SAE J2012 defines them for all makes.
		public static readonly Dictionary<string, string> FailureTypes = new Dictionary<string, string>
		{
			{ "01", "General electrical fault" }, { "02", "General signal fault" }, { "04", "Internal fault" }, { "07", "Mechanical fault" }, { "08", "Bus message fault" }, { "09", "Component fault" },
			{ "11", "Short circuit to earth" }, { "12", "Short circuit to positive" }, { "13", "Open circuit" }, { "14", "Short circuit to earth or open circuit" }, { "15", "Short circuit to positive or open circuit" },
			{ "16", "Voltage too low" }, { "17", "Voltage too high" }, { "18", "Current too low" }, { "19", "Current too high" }, { "1A", "Resistance too low" }, { "1B", "Resistance too high" },
			{ "1C", "Voltage out of range" }, { "1D", "Current out of range" }, { "1E", "Resistance out of range" }, { "1F", "Comes and goes" }, { "21", "Signal too small" }, { "22", "Signal too large" },
			{ "23", "Signal stuck low" }, { "24", "Signal stuck high" }, { "25", "Signal has the wrong shape" }, { "29", "Signal not valid" }, { "31", "No signal" }, { "36", "Frequency too low" }, { "37", "Frequency too high" }, { "38", "Frequency not right" },
			{ "41", "Checksum fault" }, { "42", "Memory fault" }, { "44", "Data memory fault" }, { "45", "Program memory fault" }, { "46", "Settings memory fault" }, { "47", "Processor fault" }, { "48", "Software supervision fault" }, { "49", "Internal electronic fault" },
			{ "4A", "Wrong component fitted" }, { "4B", "Too hot" }, { "51", "Not programmed" }, { "52", "Not activated" }, { "54", "Calibration missing" }, { "55", "Not configured" }, { "56", "Wrong configuration" },
			{ "61", "Signal calculation fault" }, { "62", "Signals don't agree" }, { "63", "Took too long" }, { "64", "Signal not plausible" }, { "67", "Signal wrong after an event" }, { "68", "Event information" },
			{ "71", "Actuator stuck" }, { "72", "Actuator stuck open" }, { "73", "Actuator stuck shut" }, { "76", "Fitted in the wrong position" }, { "77", "Position not reached" }, { "78", "Not adjusted correctly" }, { "79", "Mechanical linkage fault" },
			{ "81", "Wrong data received" }, { "82", "Message counter wrong" }, { "83", "Message check value wrong" }, { "84", "Signal below its range" }, { "85", "Signal above its range" }, { "86", "Signal not valid" }, { "87", "Message missing" }, { "88", "Bus off" },
			{ "92", "Works badly" }, { "93", "Doesn't work" }, { "94", "Works when it shouldn't" }, { "95", "Fitted wrongly" }, { "96", "Internal fault of the component" }, { "97", "Blocked" }, { "98", "Too hot" }
		};
	}

	internal static class Cars
	{
		// Sorted by name; the "any car" pack is last.
		public static List<CarPack> All = new List<CarPack>();
		public static CarPack Current = NewAny();
		public static string Problems = "";

		// The pack with general texts for the fault codes of 2004-generation body modules, or null.
		public static CarPack Body;

		private static CarPack NewAny()
		{
			CarPack p = new CarPack { Any = true, Source = "PSA-RE (Apache-2.0)" };
			p.Names.Add("Any PSA / Stellantis car");
			return p;
		}

		public static CarPack AnyCar { get { return All.Find(delegate(CarPack p) { return p.Any; }) ?? Current; } }

		// dirs: folders that may hold index.json with cars and ecus, and one-file packs (also in "private").
		public static void Load(params string[] dirs)
		{
			List<CarPack> l = new List<CarPack>();
			List<string> bad = new List<string>();
			Ecus.Clear();
			foreach (string dir in dirs)
			{
				if (!File.Exists(Path.Combine(dir, "index.json"))) { continue; }
				try
				{
					Ecus.Load(dir);
					foreach (string f in Directory.GetFiles(Path.Combine(dir, "cars"), "*.json")) { Try(f, l, bad, true); }
				}
				catch (Exception ex) { bad.Add(Txt.F("packs: {0}", ex.Message)); }
				break;
			}
			foreach (string dir in dirs)
			{
				foreach (string d in new string[] { dir, Path.Combine(dir, "private") })
				{
					if (!Directory.Exists(d)) { continue; }
					foreach (string f in Directory.GetFiles(d, "*.json")) { if (Path.GetFileName(f) != "index.json") { Try(f, l, bad, false); } }
				}
			}
			l.Sort(delegate(CarPack a, CarPack b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
			Body = l.Find(delegate(CarPack p) { return p.HasBodyTexts; });
			CarPack any = NewAny();
			l.Add(any);
			All = l;
			Current = any;
			Problems = string.Join("; ", bad.ToArray());
		}

		private static void Try(string file, List<CarPack> l, List<string> bad, bool open)
		{
			try
			{
				CarPack p = open ? CarPack.LoadOpen(file) : CarPack.Load(file);
				// A pack made for one car knows more than the open data: it takes its place.
				if (!open && p.Code.Length > 0) { l.RemoveAll(delegate(CarPack x) { return x.Code == p.Code; }); }
				l.Add(p);
			}
			catch (Exception ex) { bad.Add(Path.GetFileName(file) + ": " + ex.Message); }
		}

		public static CarPack Find(string code) { return string.IsNullOrEmpty(code) ? null : All.Find(delegate(CarPack p) { return p.Code == code; }); }

		// Units people look for first come first.
		private static readonly string[] order = new string[] { "BSI", "CMM", "BVA", "ABS", "RBG", "DAE", "CMB", "EMF", "CLIM_AV", "RAD", "BTEL" };

		public static int Rank(string node)
		{
			int i = Array.IndexOf(order, node);
			return (i >= 0) ? i : order.Length;
		}
	}

	// ---------------- which car is this? ----------------

	internal class CarGuess
	{
		public CarPack Pack;
		public int Score;
		public List<string> Why = new List<string>();
	}

	internal class CarIdentity
	{
		public string Vin = "";
		public string VinFrom = "";
		public string BsiPart = "";
		public bool? Uds;                // the BSI's generation; null = it didn't answer
		public bool Answered;            // anything answered at all
		public List<CarGuess> Guesses = new List<CarGuess>();   // best first; empty = no idea

		public CarGuess Best { get { return (this.Guesses.Count > 0) ? this.Guesses[0] : null; } }

		// The next car fits just as well.
		public bool Tie { get { return this.Guesses.Count > 1 && this.Guesses[1].Score == this.Guesses[0].Score; } }

		public string Certainty
		{
			get
			{
				if (this.Best == null) { return "not recognised"; }
				if (this.Tie) { return "one of several"; }
				return (this.Best.Score >= 60) ? "certain" : "probably";
			}
		}

		public string Text()
		{
			if (this.Best == null)
			{
				return this.Answered ? Txt.T("The car answers, but neither its VIN nor its BSI part number is in the packs.") : Txt.T("The BSI doesn't answer, so the car can't be recognised.");
			}
			List<string> names = new List<string>();
			foreach (CarGuess g in this.Guesses) { if (g.Score == this.Best.Score && names.Count < 4) { names.Add(g.Pack.Name); } }
			string s = this.Tie ? Txt.F("This is a {0}.", string.Join(Txt.T(" or a "), names.ToArray())) : ((this.Certainty == "certain") ? Txt.F("This is a {0}.", this.Best.Pack.Name) : Txt.F("This is probably a {0}.", this.Best.Pack.Name));
			return s + " " + string.Join(" ", this.Best.Why.ToArray());
		}
	}

	internal static class CarRecognizer
	{
		// Asks the BSI, and if needed the engine, who they are. Only reads.
		public static CarIdentity Read(ITransport tr)
		{
			CarIdentity id = new CarIdentity();
			List<string> partCars = null;
			CarTalk talk = new CarTalk(tr) { OpenMs = 700 };
			// The BSI of nearly every PSA car, then the ones of cars built with or after other makers.
			foreach (string a in new string[] { "752:652", "700:708", "7A0:7A1", "620:504" })
			{
				CarModule bsi = new CarModule { Tx = a.Substring(0, 3), Rx = a.Substring(4), Node = "BSI", Name = "BSI", SpeaksUds = true, SpeaksKwp = true, Other = true };
				bsi.Open.AddRange(new string[] { "1003", "10C0" });
				bsi.RawLayouts.Add(new CarLayout());
				CarLink link = talk.Open(bsi);
				if (link == null) { continue; }
				id.Answered = true;
				try
				{
					string[] where = link.Uds ? new string[] { "F190" } : new string[] { "B0", "1A:90", "1A:88" };
					foreach (string rec in where)
					{
						id.Vin = VinIn(talk.Read(rec, 900));
						if (id.Vin.Length > 0) { id.VinFrom = "BSI"; break; }
					}
					CarUnit u = talk.Identify(bsi, link.Uds, Cars.AnyCar);
					id.BsiPart = u.Part;
					partCars = u.PartCars;
					if (a == "752:652") { id.Uds = link.Uds; }
				}
				finally { talk.Close(link); }
				break;
			}
			if (id.Vin.Length == 0)
			{
				foreach (CarModule m in new CarModule[] { Engine("6A8", "688", false), Engine("7E0", "7E8", true) })
				{
					CarLink link = talk.Open(m);
					if (link == null) { continue; }
					id.Answered = true;
					try
					{
						foreach (string rec in link.Uds ? new string[] { "F190" } : new string[] { "1A:90" })
						{
							id.Vin = VinIn(talk.Read(rec, 900));
							if (id.Vin.Length > 0) { break; }
						}
						if (id.Vin.Length == 0 && m.Tx == "7E0") { id.Vin = VinIn(Bytes(tr.Send("0902", null, 1500))); }
					}
					finally { talk.Close(link); }
					if (id.Vin.Length > 0) { id.VinFrom = "engine"; break; }
				}
			}
			Judge(id, partCars);
			return id;
		}

		private static byte[] Bytes(string hex) { try { return Hex.ToBytes(hex); } catch (FormatException) { return null; } }

		private static CarModule Engine(string tx, string rx, bool obd)
		{
			CarModule m = new CarModule { Tx = tx, Rx = rx, Node = "CMM", Name = Txt.T("Engine"), SpeaksUds = true, SpeaksKwp = true, Other = true };
			m.Open.AddRange(obd ? new string[] { "1003" } : new string[] { "1003", "81" });
			m.RawLayouts.Add(new CarLayout());
			return m;
		}

		// The VIN in an answer, or "". It is 17 letters and digits without I, O and Q.
		public static string VinIn(byte[] data)
		{
			if (data == null) { return ""; }
			StringBuilder sb = new StringBuilder();
			foreach (byte b in data) { sb.Append((b >= 0x30 && b <= 0x5A) ? (char)b : ' '); }
			Match m = Regex.Match(sb.ToString(), "[A-HJ-NPR-Z0-9]{17}");
			return (m.Success && Regex.IsMatch(m.Value, "[A-Z]") && m.Value.Substring(1) != new string(m.Value[0], 16)) ? m.Value : "";
		}

		// The maker the first three characters of a VIN stand for, or "".
		public static string Maker(string vin)
		{
			if (vin.Length < 3) { return ""; }
			switch (vin.Substring(0, 3))
			{
				case "VF3": case "VR3": return "Peugeot";
				case "VF7": case "VR7": return "Citro\u00ebn";
				case "VR1": return "DS";
				case "VXK": case "W0L": case "W0V": return "Opel or Vauxhall";
				case "VXE": case "VXF": return "Vauxhall or Opel van";
				case "ZFA": return "Fiat";
				case "LDC": return "Peugeot or Citro\u00ebn made in China";
				default: return "";
			}
		}

		// Weighs what was read against every pack. partCars: codes of the cars that use this BSI, or null.
		public static void Judge(CarIdentity id, List<string> partCars)
		{
			id.Guesses.Clear();
			foreach (CarPack p in Cars.All)
			{
				if (p.Any) { continue; }
				CarGuess g = new CarGuess { Pack = p };
				CarVin v = (id.Vin.Length == 17) ? p.Vins.Find(delegate(CarVin x) { return Regex.IsMatch(id.Vin, x.Pattern); }) : null;
				if (v != null)
				{
					g.Score += v.Checked ? 60 : 40;
					g.Why.Add(Txt.F("Its VIN starts with {0}{1}", id.Vin.Substring(0, 5), v.Checked ? "." : Txt.T(", which is probably this model.")));
				}
				if (partCars != null && partCars.Contains(p.Code))
				{
					g.Score += (partCars.Count == 1) ? 40 : (partCars.Count <= 4) ? 30 : 15;
					g.Why.Add(Txt.F("Its BSI part number is used in this model{0}.", (partCars.Count > 1) ? ((partCars.Count == 2) ? Txt.T(" and 1 other") : Txt.F(" and {0} others", partCars.Count - 1)) : ""));
				}
				if (g.Score == 0) { continue; }
				// The same model name with other electronics (early and late cars).
				if (id.Uds != null && p.Versions.Count > 0)
				{
					if (p.Versions.Exists(delegate(CarVersion x) { return x.Uds == id.Uds.Value; })) { g.Score += 5; }
					else { g.Score -= 25; g.Why.Add(Txt.T("But the electronics are of another generation.")); }
				}
				if (g.Score > 0) { p.Prefer(Maker(id.Vin)); id.Guesses.Add(g); }
			}
			// A VIN says more than a part number that many cars share.
			id.Guesses.Sort(delegate(CarGuess a, CarGuess b)
			{
				int c = b.Score.CompareTo(a.Score);
				return (c != 0) ? c : string.Compare(a.Pack.Name, b.Pack.Name, StringComparison.OrdinalIgnoreCase);
			});
		}

		// After a full scan: the car most part numbers fit. Empty when they don't point anywhere.
		public static string FromParts(List<CarUnit> units, out CarPack pack)
		{
			pack = null;
			Dictionary<string, int> n = new Dictionary<string, int>();
			int known = 0;
			foreach (CarUnit u in units)
			{
				if (u.PartCars == null || u.PartCars.Count == 0) { continue; }
				known++;
				foreach (string c in u.PartCars) { n[c] = (n.ContainsKey(c) ? n[c] : 0) + 1; }
			}
			if (known < 3) { return ""; }
			int most = 0, ties = 0;
			foreach (KeyValuePair<string, int> e in n)
			{
				CarPack p = Cars.Find(e.Key);
				if (p == null) { continue; }
				if (e.Value > most) { most = e.Value; pack = p; ties = 1; }
				else if (e.Value == most) { ties++; }
			}
			if (pack == null || ties > 1 || most * 10 < known * 7) { pack = null; return ""; }
			return Txt.F("{0} of {1} known part numbers belong in a {2}.", most, known, pack.Name);
		}
	}
}
