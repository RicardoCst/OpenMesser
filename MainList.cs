// The units of the picked car in the main window's ECU list: made from its car pack, so they show the same
// names, scales and fault codes as Tools > All codes and values. They have no unlock key: reading only.
// C# 5 / .NET 4. GPL-3.0.
using System;
using System.Collections.Generic;

namespace ZoneTool
{
	internal static class MainList
	{
		// Ends the id of every module that comes from the 1007's own pack (some ids, like COMBINE, also exist for newer cars).
		public const string Suffix = "_1007";

		// Already in the list at the same address: these get the 1007's records instead of a second line.
		private static readonly Dictionary<string, string> same = new Dictionary<string, string> { { "RD4", "RD4_2004" }, { "AAS", "AAS_2004" } };

		// Already complete under their own names: BSI2004 (with "Build mapped zones") and MDPLC_2004.
		private static readonly string[] skip = new string[] { "BSI", "MDPLC", "BSM" };

		// Ids of the added modules that speak KWP.
		private static readonly HashSet<string> kwp = new HashSet<string>();

		public static bool IsKwp(string id) { return id != null && (kwp.Contains(id) || id.EndsWith(Suffix)); }

		// The program's own list with the units of this car behind it. The list given is left alone, but its
		// entries for the radio and parking aid get the pack's records.
		public static List<Module> For(List<Module> list, CarPack pack)
		{
			List<Module> r = new List<Module>();
			foreach (Module m in list)
			{
				if (IsAdded(m)) { continue; }
				if (m.Car != null) { m.Car = null; m.Asked = null; m.Zones = m.OwnZones; m.OwnZones = new List<Zone>(); m.Name = m.OwnName; }
				r.Add(m);
			}
			kwp.Clear();
			if (pack.Any) { return r; }
			if (pack.Versions.Count > 0) { AddOpen(r, pack); } else { AddPack(r, pack); }
			return r;
		}

		private static bool IsAdded(Module m) { return m.Asked != null && !same.ContainsValue(m.Id); }

		private static void AddPack(List<Module> list, CarPack pack)
		{
			foreach (CarModule c in pack.Modules)
			{
				if (Array.IndexOf(skip, c.Id) >= 0) { continue; }
				string id;
				if (!same.TryGetValue(c.Id, out id)) { id = c.Id + ((pack.Code == "A0") ? Suffix : "_" + pack.Code); }
				if (!c.SpeaksUds) { kwp.Add(id); }
				Module m = list.Find(delegate(Module x) { return x.Id == id; });
				if (m == null)
				{
					m = new Module { Id = id, Tx = c.Tx, Rx = c.Rx, Key = "", Trace = "no" };
					list.Add(m);
				}
				m.OwnName = m.Name;
				m.Name = c.PlainName;
				m.Car = m.Asked = c;
				m.OwnZones = m.Zones;
				CarModule unit = c;
				m.ZonesFrom(delegate() { return ZonesOf(m, unit.Default); });
			}
		}

		// Open data: one line for each address and protocol. Which type of engine, brakes... it is, is found out on reading.
		private static void AddOpen(List<Module> list, CarPack pack)
		{
			int own = list.Count;
			foreach (bool uds in new bool[] { true, false })
			{
				List<string> done = new List<string>();
				foreach (CarModule c in pack.Modules)
				{
					if (!(uds ? c.SpeaksUds : c.SpeaksKwp) || done.Contains(c.Address)) { continue; }
					done.Add(c.Address);
					if (!uds && Array.IndexOf(skip, c.Node) >= 0) { continue; }
					// The program's own entry can also write: keep that one.
					if (uds && list.FindIndex(0, own, delegate(Module x) { return x.Tx == c.Tx && x.Rx == c.Rx && !Module.IsKwp2004(x.Id); }) >= 0) { continue; }
					List<CarModule> at = pack.At(c, uds);
					string id = c.Node + "_" + pack.Code;
					if (list.Exists(delegate(Module x) { return x.Id == id; })) { id += "_" + (uds ? "" : "K") + c.Tx; }
					if (!uds) { kwp.Add(id); }
					string name = (at.Count == 1) ? c.PlainName : c.Kind + " (" + at.Count + " types)";
					if (!uds && list.Exists(delegate(Module x) { return x.Name == name; })) { name += ", older electronics"; }
					if (list.Exists(delegate(Module x) { return x.Name == name; })) { name += ", address " + c.Tx; }
					Module m = new Module { Id = id, Name = name, Tx = c.Tx, Rx = c.Rx, Key = "", Trace = "no" };
					m.Asked = m.Car = (at.Count == 1) ? c : Ecus.AddressOf(c);
					list.Add(m);
					CarModule unit = m.Car;
					m.ZonesFrom(delegate() { return ZonesOf(m, unit.Default); });
				}
			}
		}

		private static List<Zone> ZonesOf(Module m, CarLayout l)
		{
			List<Zone> zones = new List<Zone>();
			bool uds = !Module.IsKwp2004(m.Id);
			foreach (string rec in l.Order)
			{
				if (rec.Length != (uds ? 4 : 2)) { continue; }
				Zone z = new Zone { Id = rec, Name = NameOf(m.Car, rec, l.Records[rec]) };
				foreach (CarValue v in l.Records[rec])
				{
					if (v.Index >= 0) { continue; }
					z.Fields.Add(new Field { En = v.PlainName, Fi = v.PlainName, Type = "text", Mask = "FF", ByteStart = v.Byte, Car = v, Desc = (v.PsaName.Length > 0) ? Txt.F("PSA name: {0}", v.PsaName) : "" });
				}
				zones.Add(z);
			}
			foreach (Zone z in m.OwnZones) { if (!l.Records.ContainsKey(z.Id)) { zones.Add(z); } }
			return zones;
		}

		private static string NameOf(CarModule c, string rec, List<CarValue> vals)
		{
			string known;
			if (c.RecordNames.TryGetValue(rec, out known)) { return known; }
			if (rec == "80" || rec == "81" || rec == "F080") { return "Identification"; }
			List<string> groups = new List<string>();
			foreach (CarValue v in vals) { if (v.PlainGroup.Length > 0 && !groups.Contains(v.PlainGroup)) { groups.Add(v.PlainGroup); } }
			if (groups.Count > 3) { groups.RemoveRange(3, groups.Count - 3); groups.Add("..."); }
			return (groups.Count > 0) ? string.Join(", ", groups.ToArray()) : "Values";
		}

		// The record that holds the part number (the additive pump keeps it in D0).
		public static string PartRecord(CarModule c)
		{
			return (c.Default.Records.ContainsKey("D0") && !c.Default.Records.ContainsKey("80")) ? "D0" : "80";
		}

		// One-file packs: picks the record layout that belongs to the part number. False when the part number is that of another
		// module at the same address (several engines share one): its values would be read wrongly.
		public static bool Fit(Module m, byte[] partRecord, out string note)
		{
			note = "";
			if (m.Car == null) { return true; }
			CarPack pack = m.Car.Home;
			CarModule real = pack.Identify(m.Tx, partRecord);
			if (real != null && real != m.Car)
			{
				note = Txt.F("This car has another module at this address: {0}. Pick that one in the ECU list.", real.Name);
				return false;
			}
			m.Zones = ZonesOf(m, (real != null) ? m.Car.ByPart(partRecord) : m.Car.Default);
			string part = CarPack.PartOf(partRecord);
			if (real == null && part.Length > 0) { note = Txt.F("{0}: part number {1} is not in the pack, so some values may be shown wrongly.", m.Id, part); }
			if (m.Car.Source.Length > 0) { note = (note + " " + m.Car.Source).Trim(); }
			return true;
		}

		// Open data: the unit that answered decides which values the line has.
		public static void Take(Module m, CarUnit u, out string note)
		{
			m.Car = u.Module;
			m.Zones = ZonesOf(m, u.Layout);
			note = m.Id + ": " + u.Who() + ". " + u.Note;
		}
	}

	// Opens a session with a module of the main list. The units of a car pack accept 1003, 10C0 or 81, depending on the module.
	internal static class EcuSession
	{
		// Returns the command that ends the session ("" = none needed), or null when it didn't open.
		public static string Open(ITransport tr, Module m, int ms, out string answer)
		{
			tr.SelectEcu(m.Tx, m.Rx);
			if (m.Car == null)
			{
				answer = ProtocolCore.Ask(tr, Module.OpenCmd(m.Id), null, ms);
				return (Hex.Find(answer, Module.OpenOk(m.Id)) >= 0) ? Module.CloseCmd(m.Id) : null;
			}
			answer = "";
			bool refused = false, kwp = Module.IsKwp2004(m.Id);
			foreach (string cmd in m.Car.Open)
			{
				if ((cmd == "1003") == kwp) { continue; }
				string a = ProtocolCore.Ask(tr, cmd, null, ms);
				if (a.Length > 0) { answer = a; }
				if (cmd == "1003" && Hex.Find(a, "5003") >= 0) { return "1001"; }
				if (cmd == "10C0" && Hex.Find(a, "50C0") >= 0) { return "1081"; }
				if (cmd == "81" && Hex.Find(a, "C1") >= 0) { return "82"; }
				refused |= Hex.Find(a, "7F") >= 0;
			}
			// It is there but wants no session: most records can still be read.
			return refused ? "" : null;
		}

		public static void Close(ITransport tr, string close)
		{
			if (!string.IsNullOrEmpty(close)) { tr.Send(close, null, 300); }
		}

		// After opening: is it the module that was picked, and which layout does it use?
		public static bool Fit(ITransport tr, Module m, out string note)
		{
			note = "";
			if (m.Car == null) { return true; }
			if (m.Asked.Home != null) { return MainList.Fit(m, PartRecord(tr, m), out note); }
			MainList.Take(m, Who(tr, m), out note);
			return true;
		}

		public static CarUnit Who(ITransport tr, Module m) { return new CarTalk(tr).Identify(m.Asked, !Module.IsKwp2004(m.Id), Cars.Current); }

		// For a saved file: rows of record and hex. False when the file is of another module than the one picked.
		public static bool FitFile(Module m, List<KeyValuePair<string, string>> rows, out string note)
		{
			note = "";
			return m.Car == null || Fit(new RowsTransport(rows), m, out note);
		}

		public static byte[] PartRecord(ITransport tr, Module m)
		{
			string s = ProtocolCore.ReadZone(tr, MainList.PartRecord(m.Car), 1500);
			try { return string.IsNullOrEmpty(s) ? null : Hex.ToBytes(s); } catch (FormatException) { return null; }
		}

		// Answers reads from a list of records.
		private class RowsTransport : ITransport
		{
			private readonly List<KeyValuePair<string, string>> rows;

			public RowsTransport(List<KeyValuePair<string, string>> rows) { this.rows = rows; }

			public Action<string> Log { set { } }

			public bool IsOpen { get { return true; } }

			public string Open(string p) { return ""; }

			public void Close() { }

			public void SelectEcu(string tx, string rx) { }

			public string Send(string cmd, string[] tokens, int ms)
			{
				string rec = Records.Of(cmd);
				if (rec == null) { return ""; }
				foreach (KeyValuePair<string, string> r in this.rows) { if (r.Key.Equals(rec, StringComparison.OrdinalIgnoreCase)) { return Records.Ok(rec) + r.Value; } }
				return "";
			}
		}
	}
}
