// The car packs: what is known about the control units of each car. Two kinds of file are read:
//   packs/cars/<code>.json + packs/ecus/*.json + packs/index.json + packs/parts.txt
//       open data for all cars, made from PSA-RE by tools/mk_packs.py. Cars share the control unit files.
//   packs/private/*.json, and *.json in the "packs" folder of the user's data folder
//       a whole car in one file. A pack like this wins from the open data of the same car.
// PACKS.md describes both. No user interface and no cable here: see CarReader.cs. C# 5 / .NET 4. GPL-3.0.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ZoneTool
{
	// One value inside a record.
	internal class CarValue
	{
		private string name = "", group = "";

		// Shown in the language of the program when it is one of the words in the language file.
		public string Name { get { return Txt.T(this.name); } set { this.name = value; } }

		// As the pack writes them.
		public string PlainName { get { return this.name; } }

		public string PlainGroup { get { return this.group; } }

		public string PsaName = "";
		public string Group { get { return Txt.T(this.group); } set { this.group = value; } }

		// Place: Index/Bits in the BSI's own table, or (Index -1) byte, mask and length in the record.
		public int Index = -1;
		public int Bits;
		public int Byte;
		public int Mask;
		public int Length = 1;
		public bool LowByteFirst;

		public char Kind = 'h';          // n number, s signed number, h hex, b digits, a text, e list
		public double Factor = 1;
		public double Offset;
		public int Decimals = -1;
		public string Unit = "";
		public bool ScaleUnknown;
		public List<KeyValuePair<long, string>> States = new List<KeyValuePair<long, string>>();
		public List<CarRange> Ranges = new List<CarRange>();

		// Set for stored values whose meaning depends on the fault code in bytes 1 and 2 of the record.
		public HashSet<long> OnlyWith;

		public bool Fits(byte[] data) { return this.OnlyWith == null || (data != null && data.Length > 2 && this.OnlyWith.Contains((data[1] << 8) | data[2])); }

		// The bytes of this value; null when the answer is too short or the BSI doesn't have it.
		public byte[] Cut(byte[] data, MappedLayout layout)
		{
			if (!this.Fits(data)) { return null; }
			int at = this.Byte, len = this.Length, mask = this.Mask, shift = 0;
			if (this.Index >= 0)
			{
				MappedLayout.Item it = (layout == null) ? null : layout.Find(this.Index);
				if (it == null) { return null; }
				at = it.Byte;
				len = (it.Param.Len >= 8) ? (it.Param.Len + 7) / 8 : 1;
				mask = (it.Param.Len >= 8) ? 0 : it.Mask;
			}
			if (data == null || at + len > data.Length) { return null; }
			byte[] r = new byte[len];
			Array.Copy(data, at, r, 0, len);
			if (this.LowByteFirst) { Array.Reverse(r); }
			if (mask == 0) { return r; }
			while (((mask >> shift) & 1) == 0) { shift++; }
			long v = (Number(r) & mask) >> shift;
			// A signed value that doesn't fill its bytes: carry the sign to the front.
			long top = ((long)mask >> shift) + 1;
			if (this.Kind == 's' && (v & (top >> 1)) != 0) { v -= top; }
			for (int i = len - 1; i >= 0; i--) { r[i] = (byte)(v & 0xFF); v >>= 8; }
			return r;
		}

		// The value as a point on a graph; null when the car says it has none. States are drawn by their number.
		public double? Point(byte[] cut)
		{
			if (cut == null || cut.Length == 0 || cut.Length > 6 || this.Kind == 'a') { return null; }
			long v = Number(cut);
			if (this.Kind != 'n' && this.Kind != 's') { return v; }
			foreach (KeyValuePair<long, string> s in this.States) { if (s.Key == v) { return null; } }
			if (this.Kind == 's' && cut[0] >= 0x80) { v -= 1L << (8 * cut.Length); }
			return this.ScaleUnknown ? v : v * this.Factor + this.Offset;
		}

		// A number on a scale (temperature, voltage) or something with states (door open, switch on)?
		public bool IsNumber { get { return this.Kind == 'n' || this.Kind == 's'; } }

		private static long Number(byte[] b)
		{
			long v = 0;
			foreach (byte x in b) { v = (v << 8) | x; }
			return v;
		}

		public string Text(byte[] cut)
		{
			if (cut == null) { return Txt.T("not sent"); }
			string hex = Hex.ToStr(cut, cut.Length);
			if (this.Kind == 'a') { return Printable(cut); }
			if (cut.Length > 7) { return hex; }
			long v = Number(cut);
			foreach (KeyValuePair<long, string> s in this.States) { if (s.Key == v) { return Txt.T(s.Value); } }
			if (this.Kind == 'e')
			{
				string sum = this.Sum(v);
				return (sum != null) ? sum : (Txt.F("Value {0} (no text known)", v));
			}
			if (this.Kind == 'b') { return hex; }
			if (this.Kind == 'h') { return "0x" + hex; }
			if (this.Kind == 's' && cut.Length > 0 && cut[0] >= 0x80) { v -= 1L << (8 * cut.Length); }
			if (this.ScaleUnknown) { return Txt.F("{0} (raw; no scale known{1})", v, this.Unit.Length > 0 ? Txt.F(" for {0}", this.Unit) : ""); }
			double x = v * this.Factor + this.Offset;
			foreach (CarRange r in this.Ranges) { if (x >= r.From - 1e-4 && x <= r.To + 1e-4) { return Txt.T(r.Text); } }
			int d = this.Decimals;
			if (d < 0) { d = (this.Factor == Math.Floor(this.Factor)) ? 0 : (this.Factor >= 0.1) ? 1 : (this.Factor >= 0.01) ? 2 : 3; }
			// Packs round 0.1 V steps away here and there; never show less than the module sends.
			if (d == 0 && this.Factor < 0.51) { d = 1; }
			return x.ToString("F" + d, CultureInfo.InvariantCulture) + (this.Unit.Length > 0 ? " " + this.Unit : "");
		}

		// Lists where each value is one bit (1, 2, 4, 8...) can come combined.
		private string Sum(long v)
		{
			if (v == 0 || this.States.Count < 3) { return null; }
			List<string> parts = new List<string>();
			long left = v;
			foreach (KeyValuePair<long, string> s in this.States)
			{
				if (s.Key == 0) { continue; }
				if ((s.Key & (s.Key - 1)) != 0) { return null; }
				if ((v & s.Key) != 0) { parts.Add(Txt.T(s.Value)); left &= ~s.Key; }
			}
			return (left == 0) ? string.Join(" + ", parts.ToArray()) : null;
		}

		private static string Printable(byte[] b)
		{
			StringBuilder sb = new StringBuilder();
			bool other = false;
			foreach (byte x in b)
			{
				if (x >= 0x20 && x < 0x7F) { sb.Append((char)x); }
				else if (x != 0 && x != 0xFF) { other = true; }
			}
			string t = sb.ToString().Trim();
			if (other) { return "0x" + Hex.ToStr(b, b.Length); }
			return (t.Length > 0) ? t : Txt.T("(empty)");
		}
	}

	internal class CarRange { public double From, To; public string Text; }

	// One record layout of a module. Some modules have several, for different part numbers.
	internal class CarLayout
	{
		public string Name = "";
		public List<string> Parts = new List<string>();
		public List<string> Order = new List<string>();
		public Dictionary<string, List<CarValue>> Records = new Dictionary<string, List<CarValue>>(StringComparer.OrdinalIgnoreCase);
	}

	// Where a control unit keeps the part number it is recognised by.
	internal class PartPlace
	{
		public string Record;
		public int At, Length;

		public bool Uds { get { return Records.IsUds(this.Record); } }

		public string Cut(byte[] data)
		{
			if (data == null || data.Length < this.At + this.Length) { return ""; }
			return Hex.ToStr(data, data.Length).Substring(this.At * 2, this.Length * 2);
		}
	}

	// Record names: "80" is read with 21, "F080" with 22, "1A:87" with service 1A, "01:0C" with service 01.
	internal static class Records
	{
		public static bool IsUds(string rec) { return rec.Length == 4 || rec.StartsWith("01:"); }

		public static string Request(string rec)
		{
			if (rec.Length > 2 && rec[2] == ':') { return rec.Substring(0, 2) + rec.Substring(3); }
			return ((rec.Length == 2) ? "21" : "22") + rec;
		}

		// How a positive answer starts.
		public static string Ok(string rec)
		{
			string q = Request(rec);
			return (Convert.ToInt32(q.Substring(0, 2), 16) + 0x40).ToString("X2") + q.Substring(2);
		}

		// The record a request reads, or null when it isn't a read of one record.
		public static string Of(string request)
		{
			if (request.Length == 4 && request.StartsWith("21")) { return request.Substring(2); }
			if (request.Length == 6 && request.StartsWith("22")) { return request.Substring(2); }
			if (request.Length == 4 && (request.StartsWith("1A") || request.StartsWith("01"))) { return request.Substring(0, 2) + ":" + request.Substring(2); }
			return null;
		}
	}

	internal class CarModule
	{
		public string Id = "";
		private string name = "";
		public string Name { get { return Txt.Unit(this.name); } set { this.name = value; } }
		public string PlainName { get { return this.name; } }
		public string Node = "";         // PSA's name for the kind of unit: BSI, CMM (engine), ABS...
		public string Kind = "";         // what that is in plain words
		public string Tx = "", Rx = "";
		public List<string> Open = new List<string>();
		public string Source = "";       // where the texts come from when that isn't the pack's own source
		public bool Other;               // only an address and a name: no texts
		public int FaultSize;            // bytes per fault code in the answer; 0 = not stated
		public CarPack Home;             // set for units described inside a one-file pack
		public bool SpeaksUds, SpeaksKwp;
		public PartPlace Form;             // open data: where its part number is
		public Action<CarModule> Loader; // open data: reads the big file when it is first needed

		private Dictionary<string, string> codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		private List<CarLayout> layouts = new List<CarLayout>();
		public HashSet<string> Live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		public Dictionary<string, string> RecordNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		public Dictionary<string, string> FailureTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		public string Address { get { return this.Tx + ":" + this.Rx; } }

		// In the open data index, so its part numbers are in packs/parts.txt.
		public bool Listed { get { return this.Form != null || this.Loader != null; } }

		private void Fill()
		{
			Action<CarModule> l = this.Loader;
			if (l == null) { return; }
			lock (this) { if (this.Loader != null) { l(this); this.Loader = null; } }
		}

		public Dictionary<string, string> Codes { get { this.Fill(); return this.codes; } set { this.codes = value; } }

		public List<CarLayout> Layouts { get { this.Fill(); return this.layouts; } }

		// For the loader, which must not start itself again.
		public List<CarLayout> RawLayouts { get { return this.layouts; } }

		public Dictionary<string, string> RawCodes { get { return this.codes; } }

		// Codes of the engine, gearbox and brakes follow the P/C/U numbering; body modules have their own.
		public bool StandardCodes
		{
			get
			{
				if (this.Home != null) { return this.Codes.Count > 20; }
				return this.Tx.StartsWith("7E") || (string.CompareOrdinal(this.Tx, "6A0") >= 0 && string.CompareOrdinal(this.Tx, "6BF") <= 0);
			}
		}

		public override string ToString() { return this.Name; }

		// Records that move by themselves. Settings and identification don't.
		public bool Moves(string record)
		{
			if (record.StartsWith("01:")) { return true; }
			if (this.Home != null) { return record[0] == 'C' || record[0] == 'D'; }
			this.Fill();
			return this.Live.Contains(record) && !record.StartsWith("1A:");
		}

		// The layout made for this part number, or null.
		public CarLayout ByPart(byte[] rec80)
		{
			foreach (CarLayout l in this.Layouts) { foreach (string p in l.Parts) { if (CarPack.PartIn(rec80, p)) { return l; } } }
			return null;
		}

		public CarLayout ByPart(string part) { return this.Layouts.Find(delegate(CarLayout l) { return l.Parts.Contains(part); }); }

		// Newest is last.
		public CarLayout Default { get { return this.Layouts[this.Layouts.Count - 1]; } }
	}

	internal class CarFault
	{
		public string Code = "";         // four hex digits as the module sends them; six from newer (UDS) modules
		public int Status = -1;          // -1: this module doesn't send one
		public string Kind = "";         // "permanent", "intermittent", "pending" or ""
		public string Text = "";
		public bool Standard;            // also show the P/C/U number

		// P0405, or P0405-13 from a newer module; the plain code for body modules.
		public string Number()
		{
			if (this.Code.Length == 6) { return CarPack.Standard(this.Code.Substring(0, 4)) + "-" + this.Code.Substring(4); }
			return this.Standard ? CarPack.Standard(this.Code) : this.Code;
		}

		public string Line()
		{
			string n = this.Number();
			return this.Code + ((n != this.Code) ? " (" + n + ")" : "") + "  " + ((this.Text.Length > 0) ? this.Text : Txt.T("no text known for this code"))
				+ ((this.Kind.Length > 0) ? "  [" + Txt.T(this.Kind) + (this.Status >= 0 ? Txt.F(", status {0}", this.Status.ToString("X2")) : "") + "]" : "");
		}
	}

	internal class CarFaults
	{
		public List<CarFault> List = new List<CarFault>();

		// What was odd about the answer; empty when it added up.
		public string Doubt = "";

		// The module gave a proper answer (which may be "no codes").
		public bool Answered;
	}

	// One build of a car: the same model can have different electronics in different years.
	internal class CarVersion
	{
		public string Name = "", Arch = "", Years = "";
		public List<int> Units = new List<int>();

		public bool Uds { get { return !this.Arch.StartsWith("AEE2001") && !this.Arch.StartsWith("AEE2004"); } }
	}

	internal class CarVin { public string Pattern; public bool Checked; }

	internal class CarPack
	{
		public string Code = "";         // PSA's project code, such as A0
		public List<string> Names = new List<string>();
		public string Years = "";
		public string Source = "";
		public string Path = "";
		public bool Private;             // must not be passed on
		public bool Any;                 // the "I don't know which car" pack
		public List<CarVin> Vins = new List<CarVin>();
		public List<CarVersion> Versions = new List<CarVersion>();

		public List<CarModule> Modules = new List<CarModule>();

		// Equipment of other PSA cars of the same years. Only asked who it is and which codes it has.
		public List<CarModule> Others = new List<CarModule>();
		private string[] kinds = new string[0];
		private Dictionary<string, KeyValuePair<string, int>> circuits = new Dictionary<string, KeyValuePair<string, int>>(StringComparer.OrdinalIgnoreCase);
		private Dictionary<string, string> odd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		public string Name { get { return this.Any ? Txt.T(this.Names[0]) : (this.Names.Count > 0) ? this.Names[0] : Txt.T("Unnamed car"); } }

		// The same car is sold under several makes: show the name of the one the VIN stands for.
		public void Prefer(string maker)
		{
			foreach (string m in maker.Split(new string[] { " or " }, StringSplitOptions.RemoveEmptyEntries))
			{
				int i = this.Names.FindIndex(delegate(string n) { return n.StartsWith(m + " ", StringComparison.OrdinalIgnoreCase); });
				if (i < 0) { continue; }
				string name = this.Names[i];
				this.Names.RemoveAt(i);
				this.Names.Insert(0, name);
				return;
			}
		}

		public string Title { get { return this.Name + ((this.Years.Length > 0) ? " (" + this.Years + ")" : ""); } }

		public override string ToString() { return this.Title; }

		// How the pack explains the first digit of a body code.
		public string KindsHelp()
		{
			if (this.kinds.Length < 8) { return ""; }
			StringBuilder sb = new StringBuilder(Txt.T("\n\nBODY CODES OF THIS CAR\nThe last three digits are the circuit, the first says what is wrong. 0 to 7: another unit reported it. 8 to F: this unit found it itself."));
			for (int i = 0; i < 8; i++) { sb.Append(Txt.F("\n- {0} or {1}: {2}", i, (i + 8).ToString("X"), this.kinds[i])); }
			return sb.ToString();
		}

		public bool HasBodyTexts { get { return this.circuits.Count > 0; } }

		// ---------------- one-file packs ----------------

		public static CarPack Load(string path)
		{
			Dictionary<string, object> root = Json.File(path);
			CarPack r = new CarPack { Path = path };
			object head;
			if (root.TryGetValue("pack", out head)) { r.ReadHead((Dictionary<string, object>)head); }
			else { r.Names.Add(System.IO.Path.GetFileNameWithoutExtension(path)); }
			if (root.ContainsKey("kinds"))
			{
				List<string> k = new List<string>();
				foreach (object o in (IList)root["kinds"]) { k.Add((string)o); }
				r.kinds = k.ToArray();
			}
			List<List<KeyValuePair<long, string>>> sets = Json.Sets(root);
			if (root.ContainsKey("comp"))
			{
				foreach (KeyValuePair<string, object> e in (Dictionary<string, object>)root["comp"])
				{
					IList v = (IList)e.Value;
					r.circuits[e.Key] = new KeyValuePair<string, int>((string)v[0], Convert.ToInt32(v[1]));
				}
			}
			r.odd = Json.Texts(root, "odd");
			foreach (Dictionary<string, object> m in (IList)root["modules"]) { r.Modules.Add(r.ReadModule(m, sets)); }
			if (root.ContainsKey("others")) { foreach (Dictionary<string, object> m in (IList)root["others"]) { r.Others.Add(r.ReadOther(m)); } }
			if (r.Modules.Count == 0) { throw new InvalidDataException(Txt.T("no modules in it")); }
			return r;
		}

		public void ReadHead(Dictionary<string, object> h)
		{
			this.Code = Json.Str(h, "code");
			foreach (object o in (IList)h["names"]) { this.Names.Add((string)o); }
			this.Years = Json.Str(h, "years");
			this.Source = Json.Str(h, "source");
			this.Private = Json.Int(h, "private", 0) == 1;
			object v;
			if (!h.TryGetValue("vin", out v)) { return; }
			foreach (IList p in (IList)v)
			{
				string pattern = (string)p[0];
				new Regex(pattern);          // a mistake in a pack must show up here, not when a car is connected
				this.Vins.Add(new CarVin { Pattern = "^" + pattern, Checked = Convert.ToInt32(p[1]) == 1 });
			}
		}

		private CarModule ReadOther(Dictionary<string, object> m)
		{
			CarModule r = new CarModule { Id = Json.Str(m, "id"), Name = Json.Str(m, "name"), Tx = Json.Str(m, "tx"), Rx = Json.Str(m, "rx"), Other = true, Home = this, SpeaksKwp = true };
			r.Open.Add("10C0");
			r.Open.Add("81");
			r.Layouts.Add(new CarLayout());
			return r;
		}

		private CarModule ReadModule(Dictionary<string, object> m, List<List<KeyValuePair<long, string>>> sets)
		{
			CarModule r = new CarModule { Id = Json.Str(m, "id"), Name = Json.Str(m, "name"), Tx = Json.Str(m, "tx"), Rx = Json.Str(m, "rx"), Source = Json.Str(m, "src"), FaultSize = Json.Int(m, "dtc", 0), Home = this };
			foreach (object o in (IList)m["open"]) { r.Open.Add((string)o); }
			r.SpeaksUds = r.Open.Contains("1003");
			r.SpeaksKwp = !r.SpeaksUds || r.Open.Count > 1;
			r.Codes = Json.Texts(m, "codes");
			foreach (Dictionary<string, object> v in (IList)m["var"])
			{
				CarLayout l = new CarLayout { Name = Json.Str(v, "name") };
				foreach (object p in (IList)v["parts"]) { l.Parts.Add((string)p); }
				foreach (KeyValuePair<string, object> rec in (Dictionary<string, object>)v["recs"]) { l.Records[rec.Key] = Json.Values((IList)rec.Value, sets); }
				l.Order.AddRange(l.Records.Keys);
				l.Order.Sort(StringComparer.Ordinal);
				r.Layouts.Add(l);
			}
			if (r.Layouts.Count == 0) { r.Layouts.Add(new CarLayout()); }
			return r;
		}

		// ---------------- open data ----------------

		public static CarPack LoadOpen(string path)
		{
			Dictionary<string, object> root = Json.File(path);
			CarPack r = new CarPack { Path = path };
			r.ReadHead((Dictionary<string, object>)root["pack"]);
			foreach (Dictionary<string, object> v in (IList)root["versions"])
			{
				CarVersion x = new CarVersion { Name = Json.Str(v, "name"), Arch = Json.Str(v, "arch"), Years = Json.Str(v, "years") };
				foreach (KeyValuePair<string, object> n in (Dictionary<string, object>)v["mods"]) { foreach (object i in (IList)n.Value) { x.Units.Add(Convert.ToInt32(i)); } }
				r.Versions.Add(x);
			}
			r.UseElectronics(null);
			return r;
		}

		// Keep the units of the builds that speak this protocol; null, or no such build, = all of them.
		public void UseElectronics(bool? uds)
		{
			if (this.Versions.Count == 0) { return; }
			List<CarVersion> v = this.Versions.FindAll(delegate(CarVersion x) { return uds == null || x.Uds == uds.Value; });
			if (v.Count == 0) { v = this.Versions; }
			List<CarModule> l = new List<CarModule>();
			foreach (CarVersion x in v) { foreach (int i in x.Units) { if (i < Ecus.All.Count && !l.Contains(Ecus.All[i])) { l.Add(Ecus.All[i]); } } }
			l.Sort(delegate(CarModule a, CarModule b)
			{
				int c = Cars.Rank(a.Node).CompareTo(Cars.Rank(b.Node));
				if (c == 0) { c = string.CompareOrdinal(a.Address, b.Address); }
				return (c != 0) ? c : string.CompareOrdinal(a.Name, b.Name);
			});
			this.Modules = l;
		}

		// ---------------- modules ----------------

		public CarModule Find(string id) { return this.Modules.Find(delegate(CarModule m) { return m.Id == id; }); }

		// Which engines, brakes... can sit at this address.
		public List<CarModule> At(string tx)
		{
			List<CarModule> r = this.Modules.FindAll(delegate(CarModule m) { return m.Tx == tx; });
			return (r.Count > 0) ? r : this.Others.FindAll(delegate(CarModule m) { return m.Tx == tx; });
		}

		public List<CarModule> At(CarModule like, bool uds)
		{
			List<CarModule> r = this.Modules.FindAll(delegate(CarModule m) { return m.Address == like.Address && (uds ? m.SpeaksUds : m.SpeaksKwp); });
			if (r.Count == 0) { r = this.Others.FindAll(delegate(CarModule m) { return m.Address == like.Address; }); }
			if (r.Count == 0) { r.Add(like); }
			return r;
		}

		// The units that can be asked for by name. Where several kinds fit one address, a line comes first
		// that finds out by itself which one the car has.
		public List<CarModule> PickList()
		{
			if (this.Any || this.Modules.Count == 0) { return new List<CarModule>(Ecus.Addresses); }
			if (this.Versions.Count == 0) { return new List<CarModule>(this.Modules); }
			List<CarModule> r = new List<CarModule>();
			List<string> done = new List<string>();
			foreach (CarModule m in this.Modules)
			{
				if (done.Contains(m.Address)) { continue; }
				done.Add(m.Address);
				List<CarModule> same = this.Modules.FindAll(delegate(CarModule x) { return x.Address == m.Address; });
				if (same.Count > 1) { r.Add(Ecus.AddressOf(m)); }
				r.AddRange(same);
			}
			return r;
		}

		// Every address worth asking that this car isn't known to use, one unit for each.
		public List<CarModule> SearchList()
		{
			List<CarModule> r = new List<CarModule>(this.Others);
			foreach (CarModule m in Ecus.Addresses)
			{
				if (!Ecus.Usual(m) && !this.Any) { continue; }
				if (this.Modules.Exists(delegate(CarModule x) { return x.Address == m.Address; })) { continue; }
				if (!r.Exists(delegate(CarModule x) { return x.Address == m.Address; })) { r.Add(m); }
			}
			return r;
		}

		// The module of the main window's list; null when this car has none like it.
		public CarModule OfMain(Module m)
		{
			if (m == null) { return null; }
			if (m.Car != null) { return m.Car; }
			if (this.Versions.Count > 0 || this.Any)
			{
				bool uds = !Module.IsKwp2004(m.Id);
				return this.Modules.Find(delegate(CarModule x) { return x.Tx == m.Tx && x.Rx == m.Rx && (uds ? x.SpeaksUds : x.SpeaksKwp); });
			}
			return this.OfMain(m.Id);
		}

		public CarModule OfMain(string mainId)
		{
			if (mainId != null && mainId.EndsWith(MainList.Suffix)) { return this.Find(mainId.Substring(0, mainId.Length - MainList.Suffix.Length)); }
			switch (mainId)
			{
				case "BSI2004": return this.Find("BSI");
				case "CMB2004": return this.Find("COMBINE");
				case "EMF2004": return this.Find("EMF");
				case "RD4_2004": return this.Find("RD4");
				case "CLIM_2004": return this.Find("CLIM");
				case "AAS_2004": return this.Find("AAS");
				case "MDPLC_2004": return this.Find("MDPLC");
				default: return null;
			}
		}

		// Is this part number the one in record 80? Packs may list one without the leading 96 and trailing 80.
		public static bool PartIn(byte[] rec80, string part)
		{
			if (rec80 == null || rec80.Length < 5 || part.Length < 6) { return false; }
			string hex = Hex.ToStr(rec80, rec80.Length);
			if (part.Length == 6) { return hex.Substring(2, 6) == part || hex.Substring(0, 6) == part; }
			return Hex.Find(hex, part) >= 0;
		}

		// The module at this address whose part number answers; null = none we know. One-file packs only.
		public CarModule Identify(string tx, byte[] rec80)
		{
			foreach (CarModule m in this.At(tx)) { if (m.Home != null && m.ByPart(rec80) != null) { return m; } }
			return null;
		}

		// "9664180580", or "" when record 80 doesn't start with one.
		public static string PartOf(byte[] rec80)
		{
			if (rec80 == null || rec80.Length < 5) { return ""; }
			string hex = Hex.ToStr(rec80, 5);
			return Regex.IsMatch(hex, "^[0-9]{10}$") && hex != "0000000000" ? hex : "";
		}

		// ---------------- fault codes ----------------

		// Text of a code, or "". mod may be null: then only the general body list is used.
		public string FaultText(CarModule mod, string code)
		{
			string t;
			code = code.ToUpperInvariant();
			if (mod != null)
			{
				if (mod.Codes.TryGetValue(code, out t)) { return t; }
				if (code.Length == 6)
				{
					string type, four = code.Substring(0, 4);
					bool known = mod.FailureTypes.TryGetValue(four + "/" + code.Substring(4), out type) || mod.FailureTypes.TryGetValue(code.Substring(4), out type) || Ecus.FailureTypes.TryGetValue(code.Substring(4), out type);
					if (!mod.Codes.TryGetValue(four, out t)) { t = ""; }
					return (t.Length > 0) ? t + (known ? ". " + Txt.T(type) : "") : "";
				}
			}
			if (code.Length != 4) { return ""; }
			// The engine, gearbox and brakes number their faults differently: the body list would lie.
			// The same goes for unknown equipment on the engine side (addresses 6xx).
			if (mod != null && (mod.StandardCodes || (mod.Other && mod.Tx.StartsWith("6")))) { return ""; }
			if (this.HasBodyTexts) { return this.BodyText(code); }
			CarPack b = Cars.Body;
			t = (b == null) ? "" : b.BodyText(code);
			return (t.Length > 0) ? Txt.F("{0} (text of the {1})", t, b.Name) : "";
		}

		// Body modules: the last three digits say which circuit, the first digit what is wrong with it.
		public string BodyText(string code)
		{
			string t;
			if (code.Length != 4) { return ""; }
			if (this.odd.TryGetValue(code, out t)) { return t; }
			KeyValuePair<string, int> c;
			if (!this.circuits.TryGetValue(code.Substring(1), out c)) { return ""; }
			int first = Convert.ToInt32(code.Substring(0, 1), 16);
			string place = (first >= 8) ? Txt.T("local") : Txt.T("distant");
			return c.Key + ((c.Value == 2 && this.kinds.Length > 7) ? ", " + this.kinds[first & 7] + ", " + place : (c.Value >= 1) ? ", " + place : "");
		}

		// Why there is no list of fault codes in this answer.
		internal static string NoList(string answer)
		{
			if (answer.Length == 0) { return Txt.T("The module didn't answer the question for its fault codes."); }
			return (answer.Length >= 6 && answer.Substring(answer.Length - 6).StartsWith("7F") && answer.EndsWith("21")) ? Txt.T("The module was busy every time it was asked, so its fault codes aren't known.") : Txt.T("The module gave no list of fault codes.");
		}

		// Answer to 1902xx: 59 02, which status bits the module knows, then four bytes for each code.
		public CarFaults ReadUdsFaults(CarModule mod, string answer)
		{
			CarFaults r = new CarFaults();
			answer = (answer ?? "").Replace(" ", "");
			int at = Hex.Find(answer, "5902");
			if (at < 0) { r.Doubt = NoList(answer); return r; }
			byte[] d = Hex.ToBytes(answer.Substring(at));
			r.Answered = true;
			if (d.Length > 3 && (d.Length - 3) % 4 != 0) { r.Doubt = Txt.F("The answer has {0} bytes of codes, which isn't a multiple of 4. Check the codes against the raw answer.", d.Length - 3); }
			for (int p = 3; p + 4 <= d.Length; p += 4)
			{
				CarFault f = new CarFault { Code = d[p].ToString("X2") + d[p + 1].ToString("X2") + d[p + 2].ToString("X2"), Status = d[p + 3], Standard = true };
				if (f.Code == "000000") { continue; }
				// Bit 0: the last test failed. Bit 3: confirmed. Bit 2: seen, not confirmed yet.
				if ((f.Status & 0x0D) == 0) { continue; }
				f.Kind = ((f.Status & 1) != 0) ? "permanent" : ((f.Status & 8) != 0) ? "intermittent" : "pending";
				f.Text = this.FaultText(mod, f.Code);
				r.List.Add(f);
			}
			return r;
		}

		// Answer to 17FF00: 57, how many, then the codes. Some modules send two bytes for each code and some
		// add a status byte, so the size is worked out from the length of the answer.
		public CarFaults ReadFaults(CarModule mod, string answer)
		{
			if (Hex.Find((answer ?? "").Replace(" ", ""), "5902") == 0) { return this.ReadUdsFaults(mod, answer); }
			CarFaults r = new CarFaults();
			answer = (answer ?? "").Replace(" ", "");
			int at = Hex.Find(answer, "57");
			if (at < 0) { r.Doubt = NoList(answer); return r; }
			byte[] d = Hex.ToBytes(answer.Substring(at));
			if (d.Length < 2) { r.Doubt = Txt.T("The answer is cut off."); return r; }
			r.Answered = true;
			int n = d[1], have = d.Length - 2, start = 2, permanent = -1;
			int size = (mod == null) ? 0 : mod.FaultSize;
			if (n == 0) { return r; }
			if (mod != null && mod.Id == "BOITIER_TELEMATIQUE" && have == 2 * n + 1) { permanent = d[2]; start = 3; size = 2; }
			else if (mod != null && mod.Id == "DSG" && have == 2 * n + 2) { start = 4; size = 2; }
			else if (have == 2 * n) { size = 2; }
			else if (have == 3 * n) { size = 3; }
			else
			{
				if (size == 0) { size = (have > 3 * n) ? 3 : 2; }
				r.Doubt = Txt.F("The answer has {0} bytes for {1} codes, which doesn't add up. Check the codes against the raw answer.", have, n);
			}
			for (int i = 0; i < n && start + (i + 1) * size <= d.Length; i++)
			{
				int p = start + i * size;
				CarFault f = new CarFault { Code = d[p].ToString("X2") + d[p + 1].ToString("X2") };
				if (size == 3)
				{
					f.Status = d[p + 2];
					f.Kind = (f.Status < 0x28) ? "intermittent" : "permanent";
				}
				else if (permanent >= 0) { f.Kind = (i < permanent) ? "permanent" : "intermittent"; }
				f.Text = this.FaultText(mod, f.Code);
				f.Standard = mod != null && mod.StandardCodes;
				r.List.Add(f);
			}
			return r;
		}

		// More than one module fits the address and the part number didn't settle it: give every meaning.
		public CarFaults ReadFaults(List<CarModule> maybe, string answer)
		{
			CarFaults r = this.ReadFaults((maybe.Count > 0) ? maybe[0] : null, answer);
			if (maybe.Count < 2) { return r; }
			foreach (CarFault f in r.List)
			{
				Dictionary<string, List<string>> who = new Dictionary<string, List<string>>();
				List<string> parts = new List<string>();
				foreach (CarModule m in maybe)
				{
					string t = this.FaultText(m, f.Code);
					if (t.Length == 0) { continue; }
					if (!who.ContainsKey(t)) { who[t] = new List<string>(); parts.Add(t); }
					who[t].Add(m.Name);
				}
				bool several = parts.Count > 1;
				for (int i = 0; i < parts.Count && several; i++)
				{
					List<string> w = who[parts[i]];
					parts[i] = Txt.F("{0} (if {1})", parts[i], (w.Count > 3) ? Txt.F("{0} or {1} others", w[0], w.Count - 1) : string.Join(Txt.T(" or "), w.ToArray()));
				}
				if (parts.Count > 3) { int more = parts.Count - 3; parts.RemoveRange(3, more); parts.Add(Txt.F("or one of {0} other meanings", more)); }
				f.Text = string.Join("; ", parts.ToArray());
			}
			return r;
		}

		// The numbering other tools use for engine, gearbox and brake codes: 0109 -> P0109, C029 -> U0029.
		public static string Standard(string code)
		{
			int v = Convert.ToInt32(code, 16);
			return "PCBU"[v >> 14] + ((v >> 12) & 3).ToString() + (v & 0xFFF).ToString("X3");
		}

		// Look a code up without a car. Every meaning it can have, with the module it belongs to.
		public List<string> LookUp(string text, int most)
		{
			List<string> r = new List<string>();
			string q = (text ?? "").Trim();
			if (q.Length == 0) { return r; }
			string code = q.ToUpperInvariant().Replace(" ", "").Replace("-", "");
			if (Regex.IsMatch(code, "^[PCBU][0-3][0-9A-F]{3}([0-9A-F]{2})?$"))
			{
				code = (("PCBU".IndexOf(code[0]) << 2) | (code[1] - '0')).ToString("X1") + code.Substring(2);
			}
			if (Regex.IsMatch(code, "^[0-9A-F]{4}([0-9A-F]{2})?$"))
			{
				string t = this.BodyText(code);
				if (t.Length > 0) { r.Add(Txt.F("{0}  {1}  (body and comfort modules)", code, t)); }
				foreach (CarModule m in this.Modules)
				{
					if (!m.Codes.TryGetValue(code, out t)) { t = (code.Length == 6 && m.Codes.ContainsKey(code.Substring(0, 4))) ? this.FaultText(m, code) : ""; }
					if (t.Length > 0) { r.Add(code + "  " + t + "  (" + m.Name + ")"); }
				}
				return r;
			}
			// Words: all of them must be in the text.
			string[] words = q.ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			foreach (CarModule m in this.Modules)
			{
				foreach (KeyValuePair<string, string> e in m.Codes)
				{
					if (r.Count >= most) { return r; }
					if (Has(e.Value, words)) { r.Add(e.Key + "  " + e.Value + "  (" + m.Name + ")"); }
				}
			}
			foreach (KeyValuePair<string, KeyValuePair<string, int>> c in this.circuits)
			{
				if (r.Count >= most) { return r; }
				if (Has(c.Value.Key, words)) { r.Add("?" + c.Key + "  " + c.Value.Key + (c.Value.Value > 0 ? Txt.T("  (body and comfort modules; first digit = what is wrong)") : Txt.T("  (body and comfort modules)"))); }
			}
			return r;
		}

		private static bool Has(string text, string[] words)
		{
			string t = text.ToLowerInvariant();
			foreach (string w in words) { if (t.IndexOf(w, StringComparison.Ordinal) < 0) { return false; } }
			return true;
		}

		// ---------------- the BSI's own table ----------------

		// Lengths: PSA-RE's list has every index, also the ones without a name.
		public static MappedLayout BsiLayout(string record, List<int> present, List<CarValue> vals)
		{
			List<MappedParam> defs = new List<MappedParam>();
			List<MappedParam> known;
			if (vals != null)
			{
				foreach (CarValue v in vals) { if (v.Index >= 0) { defs.Add(new MappedParam { Index = v.Index, Len = v.Bits, Label = v.Name }); } }
			}
			if (Data.MappedParams.TryGetValue(record, out known)) { defs.AddRange(known); }
			return MappedLayout.Build(defs, present);
		}
	}

	// Reading the pack files.
	internal static class Json
	{
		public static Dictionary<string, object> File(string path) { return Parse(System.IO.File.ReadAllText(path, Encoding.UTF8)); }

		public static Dictionary<string, object> Parse(string text)
		{
			JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 100 };
			return (Dictionary<string, object>)js.DeserializeObject(text);
		}

		public static List<List<KeyValuePair<long, string>>> Sets(Dictionary<string, object> root)
		{
			List<List<KeyValuePair<long, string>>> sets = new List<List<KeyValuePair<long, string>>>();
			if (!root.ContainsKey("sets")) { return sets; }
			foreach (IList set in (IList)root["sets"])
			{
				List<KeyValuePair<long, string>> l = new List<KeyValuePair<long, string>>();
				foreach (IList s in set) { l.Add(new KeyValuePair<long, string>(Convert.ToInt64(s[0], CultureInfo.InvariantCulture), (string)s[1])); }
				sets.Add(l);
			}
			return sets;
		}

		public static List<CarValue> Values(IList list, List<List<KeyValuePair<long, string>>> sets)
		{
			List<CarValue> vals = new List<CarValue>();
			foreach (Dictionary<string, object> x in list) { vals.Add(Value(x, sets)); }
			return vals;
		}

		private static CarValue Value(Dictionary<string, object> x, List<List<KeyValuePair<long, string>>> sets)
		{
			CarValue v = new CarValue
			{
				Name = Str(x, "n"), PsaName = Str(x, "p"), Group = Str(x, "g"), Index = Int(x, "x", -1), Bits = Int(x, "w", 0), Byte = Int(x, "b", 0),
				Mask = Int(x, "m", 0), Length = Int(x, "l", 1), LowByteFirst = Int(x, "r", 0) == 1, Factor = Num(x, "f", 1), Offset = Num(x, "o", 0),
				Decimals = Int(x, "d", -1), Unit = Str(x, "u"), ScaleUnknown = x.ContainsKey("q")
			};
			string kind = Str(x, "k");
			if (kind.Length > 0) { v.Kind = kind[0]; }
			if (x.ContainsKey("s")) { v.States = sets[Int(x, "s", 0)]; }
			if (x.ContainsKey("c"))
			{
				v.OnlyWith = new HashSet<long>();
				foreach (object set in (IList)x["c"]) { foreach (KeyValuePair<long, string> e in sets[Convert.ToInt32(set)]) { v.OnlyWith.Add(e.Key); } }
			}
			if (x.ContainsKey("i"))
			{
				foreach (IList i in (IList)x["i"])
				{
					v.Ranges.Add(new CarRange { From = Convert.ToDouble(i[0], CultureInfo.InvariantCulture), To = Convert.ToDouble(i[1], CultureInfo.InvariantCulture), Text = (string)i[2] });
				}
			}
			return v;
		}

		public static string Str(Dictionary<string, object> d, string k) { object o; return (d.TryGetValue(k, out o) && o != null) ? o.ToString() : ""; }

		public static int Int(Dictionary<string, object> d, string k, int none)
		{
			object o;
			return (d.TryGetValue(k, out o) && o != null) ? Convert.ToInt32(o, CultureInfo.InvariantCulture) : none;
		}

		public static double Num(Dictionary<string, object> d, string k, double none)
		{
			object o;
			return (d.TryGetValue(k, out o) && o != null) ? Convert.ToDouble(o, CultureInfo.InvariantCulture) : none;
		}

		public static Dictionary<string, string> Texts(Dictionary<string, object> d, string key)
		{
			Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			object o;
			if (d.TryGetValue(key, out o)) { foreach (KeyValuePair<string, object> e in (Dictionary<string, object>)o) { r[e.Key] = (string)e.Value; } }
			return r;
		}
	}
}
