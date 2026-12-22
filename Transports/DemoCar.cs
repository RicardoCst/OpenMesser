// An invented car of the picked model, so everything can be tried without a car. The modules, part numbers
// and records are real ones; the VIN, values and fault codes are made up. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace ZoneTool
{
	internal class DemoCar : ITransport
	{
		// What the invented 1007 has, when its own pack is there.
		private static readonly string[] Fitted = new string[] { "BSI", "MDPLC", "RHF", "COM2005", "COMBINE", "EMF", "CLIM", "SAC_GONFLABLE", "ABS_MK70.1", "DAE", "MM6LPC", "RD4" };

		// Shows what the search for unlisted modules finds.
		private const string Extra = "BSR";

		private static readonly Dictionary<string, string> faults1007 = new Dictionary<string, string>
		{
			{ "BSI", "5702C4AE6094A420" }, { "MDPLC", "5702AD0CCD07" }, { "MM6LPC", "5701040520" }
		};

		private static readonly string[] usualNodes = new string[] { "BSI", "CMM", "BVA", "ABS", "RBG", "DAE", "CMB", "EMF", "CLIM_AV", "RAD", "BTEL", "HDC", "AAS", "EDP_C", "EDP_P", "DSG" };

		private class Fit
		{
			public CarModule Module;
			public bool Uds;
			public string Part = "";
			public string Faults = "";       // answer to the request for fault codes
		}

		private readonly Func<long> now;
		private readonly List<Fit> fitted = new List<Fit>();
		private Fit cur;
		private string tx = "", rx = "";

		public readonly CarPack Pack;
		public readonly string Vin;

		public DemoCar(CarPack pack) : this(pack, null) { }

		public DemoCar(CarPack pack, Func<long> clock)
		{
			Stopwatch sw = Stopwatch.StartNew();
			this.now = clock ?? delegate() { return sw.ElapsedMilliseconds; };
			// Without a car picked: any car will do.
			if (pack.Any) { pack = Cars.Find("T9") ?? Cars.All.Find(delegate(CarPack p) { return !p.Any; }) ?? pack; }
			this.Pack = pack;
			this.Vin = Invent(pack);
			if (pack.Versions.Count > 0) { this.FitOpen(); } else { this.Fit1007(); }
		}

		// A VIN that fits the pack's first pattern; the serial number is obviously made up.
		private static string Invent(CarPack p)
		{
			string s = "VF300";
			if (p.Vins.Count > 0)
			{
				s = p.Vins[0].Pattern.TrimStart('^');
				s = System.Text.RegularExpressions.Regex.Replace(s, @"\(([^|)]*)[^)]*\)", "$1");
				s = System.Text.RegularExpressions.Regex.Replace(s, @"\[(.)[^\]]*\]", "$1");
			}
			return (s + "A1B2C3D4").Substring(0, 9) + "00012345";
		}

		private void Fit1007()
		{
			foreach (string id in Fitted)
			{
				CarModule m = this.Pack.Find(id);
				string f;
				if (m != null) { this.fitted.Add(new Fit { Module = m, Faults = faults1007.TryGetValue(id, out f) ? f : "5700" }); }
			}
			if (this.fitted.Count == 0) { foreach (CarModule m in this.Pack.Modules) { if (!this.At(m)) { this.fitted.Add(new Fit { Module = m, Uds = m.SpeaksUds, Faults = m.SpeaksUds ? "5902FF" : "5700" }); } } }
			CarModule x = this.Pack.Others.Find(delegate(CarModule m) { return m.Id == Extra; });
			if (x != null) { this.fitted.Add(new Fit { Module = x, Faults = "5700" }); }
		}

		private bool At(CarModule m) { return this.fitted.Exists(delegate(Fit f) { return f.Module.Address == m.Address; }); }

		private void FitOpen()
		{
			CarVersion last = this.Pack.Versions[this.Pack.Versions.Count - 1];
			foreach (string node in usualNodes)
			{
				List<CarModule> can = new List<CarModule>();
				foreach (int i in last.Units) { if (Ecus.All[i].Node == node && Ecus.All[i].Form != null) { can.Add(Ecus.All[i]); } }
				Fit best = null;
				foreach (CarModule m in can)
				{
					string part = Ecus.PartFor(m, this.Pack.Code);
					if (part.Length == 0 || this.At(m) || (best != null && best.Part.Length > 0)) { continue; }
					best = new Fit { Module = m, Uds = m.Form.Uds, Part = part };
				}
				if (best == null)
				{
					// No part number known for this car: it shows how the program copes with that.
					CarModule m = can.Find(delegate(CarModule x) { return !this.At(x); });
					if (m == null) { continue; }
					best = new Fit { Module = m, Uds = m.Form.Uds };
				}
				this.InventFaults(best);
				this.fitted.Add(best);
			}
		}

		// The engine has a fault now, the brakes missed a message once, the parking aid had one before.
		private void InventFaults(Fit f)
		{
			string node = f.Module.Node, code = null;
			bool bus = node == "ABS";
			if (node == "CMM" || node == "ABS" || node == "AAS" || node == "HDC")
			{
				foreach (string c in f.Module.Codes.Keys)
				{
					if (c.Length != 4 || c == "0000") { continue; }
					bool u = CarPack.Standard(c)[0] == 'U';
					if (u != bus) { continue; }
					if (code == null || string.CompareOrdinal(c, code) < 0) { code = c; }
				}
			}
			if (f.Uds) { f.Faults = "5902FF" + ((code == null) ? "" : code + (bus ? "8708" : (node == "CMM") ? "1309" : "1108")); }
			else { f.Faults = (code == null) ? "5700" : "5701" + code + ((node == "CMM") ? "60" : "20"); }
		}

		public Action<string> Log { set { } }

		public bool IsOpen { get { return true; } }

		public string Open(string p) { return ""; }

		public void Close() { }

		public void SelectEcu(string t, string r)
		{
			this.tx = t;
			this.rx = r;
			this.cur = this.fitted.Find(delegate(Fit f) { return f.Module.Tx == t && f.Module.Rx == r; });
		}

		public string Send(string cmd, string[] tokens, int maxMs)
		{
			return Recorder.Pass(this.tx, this.rx, cmd, delegate() { return this.SendNow((cmd ?? "").ToUpperInvariant()); });
		}

		private string SendNow(string cmd)
		{
			if (this.tx == Obd.Module.Tx && this.cur == null)
			{
				if (cmd == "1003") { return "500300320102"; }
				if (cmd == "1001") { return "5001"; }
				if (cmd == "22F190") { return "62F190" + Hex.ToStr(Encoding.ASCII.GetBytes(this.Vin), 17); }
				if (cmd == "19020C") { return "5902FF"; }
				if (cmd == "0902") { return "490201" + Hex.ToStr(Encoding.ASCII.GetBytes(this.Vin), 17); }
				return Obd.Demo(cmd, Math.Sin(this.now() / 3000.0) + 0.2 * Math.Sin(this.now() / 400.0));
			}
			if (this.cur == null) { return ""; }
			CarModule m = this.cur.Module;
			bool uds = this.cur.Uds;
			string first = uds ? "1003" : m.Open.Find(delegate(string c) { return c != "1003"; });
			switch (cmd)
			{
				case "1003": return uds ? "500300320102" : "7F1012";
				case "10C0": return (first == "10C0") ? "50C0" : "7F1012";
				case "81": return (first == "81") ? "C1EF8F" : "7F8111";
				case "1001": return "5001";
				case "1081": return "5081";
				case "82": return "C2";
				case "3E": case "3E00": return "7E";
				case "17FF00": return uds ? "7F1711" : this.cur.Faults;
				case "17FFFF": return uds ? "7F1711" : "5700";
				case "19020C": return uds ? this.cur.Faults : "7F1911";
			}
			if (cmd.StartsWith("35") && cmd.Length == 12 && m.Node.Length == 0 && m.Id == "BSI") { return MappedLayout.Answer(cmd, this.Table(cmd.Substring(2, 2))); }
			if (cmd.StartsWith("35") && cmd.Length == 12 && m.Node == "BSI" && !uds) { return MappedLayout.Answer(cmd, this.Table(cmd.Substring(2, 2))); }
			if (cmd == "2180" && m.Other) { return "6180966388888000060000000000010001"; }
			string rec = Records.Of(cmd);
			bool bsi = m.Tx == "752" || m.Node == "BSI";
			if (rec != null && bsi && rec == (uds ? "F190" : "B0")) { return Records.Ok(rec) + Hex.ToStr(Encoding.ASCII.GetBytes(this.Vin), 17); }
			if (rec != null && Records.IsUds(rec) == uds)
			{
				bool ident = m.Form != null && m.Form.Record == rec;
				if (m.Default.Records.ContainsKey(rec) || ident) { return Records.Ok(rec) + this.Record(rec, ident); }
			}
			return "7F" + cmd.PadRight(2, '0').Substring(0, 2) + "12";
		}

		private static List<int> Present(List<CarValue> vals)
		{
			List<int> r = new List<int>();
			foreach (CarValue v in vals) { if (v.Index >= 0 && v.Index < 0xFF && !r.Contains(v.Index)) { r.Add(v.Index); } }
			r.Sort();
			return r;
		}

		private string Table(string root)
		{
			StringBuilder sb = new StringBuilder();
			foreach (KeyValuePair<string, List<CarValue>> r in this.cur.Module.Default.Records)
			{
				if (r.Key[0] != root[0]) { continue; }
				List<int> p = Present(r.Value);
				if (p.Count == 0) { continue; }
				sb.Append("0" + r.Key[1]);
				foreach (int i in p) { sb.Append(i.ToString("X2")); }
				sb.Append("FF");
			}
			return sb.ToString();
		}

		// A raw number that shows as something believable for its unit; null when there is none.
		private static long? Believable(CarValue v, double wave, int bits)
		{
			double x;
			string u = v.Unit.ToLowerInvariant(), n = v.Name.ToLowerInvariant();
			if (u == "v" || u == "volts" || u == "volt") { x = 13.4 + 0.7 * wave; }
			else if (u.Contains("\u00b0c") || u.Contains("degree")) { x = (n.Contains("ext") || n.Contains("outside")) ? 17 + wave : (n.Contains("cabin") || n.Contains("compartment")) ? 21 + 2 * wave : 84 + 7 * wave; }
			else if (u.Contains("rpm") || u.Contains("tr/min") || u.Contains("rev/min")) { x = 860 + 45 * wave; }
			else if (u == "%") { x = 38 + 22 * wave; }
			else if (u.Contains("bar") && !u.Contains("mbar")) { x = 2.4 + 0.2 * wave; }
			else { return null; }
			if (v.Factor == 0) { return null; }
			double raw = Math.Round((x - v.Offset) / v.Factor);
			return (raw >= 0 && raw < Math.Pow(2, Math.Min(bits, 40)) - 1) ? (long?)raw : null;
		}

		private string Record(string id, bool ident)
		{
			List<CarValue> vals;
			if (!this.cur.Module.Default.Records.TryGetValue(id, out vals)) { vals = new List<CarValue>(); }
			MappedLayout lay = vals.Exists(delegate(CarValue v) { return v.Index >= 0; }) ? CarPack.BsiLayout(id, Present(vals), vals) : null;
			int size = (lay != null) ? lay.ByteCount : 0;
			foreach (CarValue v in vals) { if (v.Index < 0) { size = Math.Max(size, v.Byte + v.Length); } }
			byte[] d = new byte[size];
			int n = 0;
			foreach (CarValue v in vals)
			{
				n++;
				int at = v.Byte, len = v.Length, mask = v.Mask;
				if (lay != null)
				{
					MappedLayout.Item it = lay.Find(v.Index);
					if (it == null) { continue; }
					at = it.Byte;
					len = Math.Max(1, (it.Param.Len + 7) / 8);
					mask = (it.Param.Len < 8) ? it.Mask : 0;
				}
				long x = (v.States.Count > 0) ? v.States[0].Key : v.IsNumber ? 90 + (long)(20 * Math.Sin(this.now() / 3000.0 + n)) : 0;
				if (v.IsNumber && len <= 4)
				{
					int bits = 8 * len;
					if (mask != 0) { bits = 0; for (int k = mask; k != 0; k >>= 1) { bits += k & 1; } }
					x = Believable(v, Math.Sin(this.now() / 3000.0 + n), bits) ?? x;
					if (bits < 8) { x &= (1L << bits) - 1; }
				}
				if (v.LowByteFirst && len > 1) { long y = 0; for (int i = 0; i < len; i++) { y = (y << 8) | ((x >> (8 * i)) & 0xFF); } x = y; }
				// One switch in the first live record moves now and then.
				if (v.States.Count > 1 && n % 9 == 4 && this.cur.Module.Moves(id) && (this.now() / 2500 + n) % 4 == 0) { x = v.States[1].Key; }
				if (mask != 0) { for (int m = mask; (m & 1) == 0; m >>= 1) { x <<= 1; } x &= mask; }
				for (int i = len - 1; i >= 0; i--) { d[at + i] |= (byte)(x & 0xFF); x >>= 8; }
			}
			if (id == "80" && !ident && this.cur.Module.Home != null && this.cur.Module.Default.Parts.Count > 0 && this.cur.Module.Default.Parts[0].Length == 10)
			{
				byte[] p = Hex.ToBytes(this.cur.Module.Default.Parts[0]);
				Array.Copy(p, d, Math.Min(5, d.Length));
			}
			if (ident)
			{
				PartPlace f = this.cur.Module.Form;
				if (d.Length < f.At + f.Length) { Array.Resize(ref d, f.At + f.Length + 4); }
				if (this.cur.Part.Length > 0) { Array.Copy(Hex.ToBytes(this.cur.Part), 0, d, f.At, f.Length); }
			}
			return Hex.ToStr(d, d.Length);
		}
	}
}
