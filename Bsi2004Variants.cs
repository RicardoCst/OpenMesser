// AEE2004 BSI identification from PSA-RE data (bsi2004-variants.json), plus the Peugeot 1007 notes.
// Added 2026-12-21. GPL-3.0. Data: prototux/PSA-RE (Apache-2.0).
// C# 5 / .NET Framework 4.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ZoneTool
{
	internal static class Bsi2004Variants
	{
		// part number (10 digits) -> PSA-RE variant names
		private static readonly Dictionary<string, List<string>> parts = new Dictionary<string, List<string>>();
		// LID (2 hex) -> name, variant patterns ("A51_*", "T84_V1", ...)
		private static readonly Dictionary<string, string> lidName = new Dictionary<string, string>();
		private static readonly Dictionary<string, List<string>> lidVariants = new Dictionary<string, List<string>>();
		// variant -> "main" or the PSA-RE alternative-layout family ("M59/T3", "LA/M69", ...)
		private static readonly Dictionary<string, string> layout = new Dictionary<string, string>();
		// supplier code (4 hex, from 21 80 bytes 6-7) -> name, and -> configuration unlock key
		private static readonly Dictionary<string, string> suppliers = new Dictionary<string, string>();
		private static readonly Dictionary<string, string> supplierKeys = new Dictionary<string, string>();
		public static bool Loaded;

		// BSIs known to be fitted to the full-CAN Peugeot 1007 (seller listings of 1007 BSIs) and their
		// configuration unlock key (psa-seedkey-algorithm ECU_KEYS: BSI VALEO B2B2, BSI JCAE B0B0).
		// The Siemens key is not public, so writing is not possible on that BSI.
		public static readonly string[][] Known1007 = new string[][]
		{
			new string[] { "9663798380", "Valeo BSI 2004 P07-00", "B2B2" },
			new string[] { "9661633380", "Siemens BSI 2004 F04-00", "" }
		};

		public static void Load(string path)
		{
			try
			{
				if (!File.Exists(path)) { return; }
				JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 16777216 };
				Dictionary<string, object> root = js.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
				if (root == null) { return; }
				Dictionary<string, object> vars = root.ContainsKey("variants") ? root["variants"] as Dictionary<string, object> : null;
				if (vars != null)
				{
					foreach (KeyValuePair<string, object> v in vars)
					{
						Dictionary<string, object> vd = v.Value as Dictionary<string, object>;
						if (vd == null || !vd.ContainsKey("parts")) { continue; }
						layout[v.Key] = vd.ContainsKey("layout") ? Convert.ToString(vd["layout"]) : "main";
						object[] pl = vd["parts"] as object[];
						if (pl == null) { continue; }
						foreach (object p in pl)
						{
							string pn = Convert.ToString(p);
							List<string> l;
							if (!parts.TryGetValue(pn, out l)) { l = new List<string>(); parts[pn] = l; }
							if (!l.Contains(v.Key)) { l.Add(v.Key); }
						}
					}
				}
				Dictionary<string, object> lids = root.ContainsKey("lids") ? root["lids"] as Dictionary<string, object> : null;
				if (lids != null)
				{
					foreach (KeyValuePair<string, object> e in lids)
					{
						Dictionary<string, object> ld = e.Value as Dictionary<string, object>;
						if (ld == null) { continue; }
						lidName[e.Key] = ld.ContainsKey("name") ? Convert.ToString(ld["name"]) : e.Key;
						List<string> pats = new List<string>();
						object[] vl = ld.ContainsKey("variants") ? ld["variants"] as object[] : null;
						if (vl != null) { foreach (object o in vl) { pats.Add(Convert.ToString(o)); } }
						lidVariants[e.Key] = pats;
					}
				}
				LoadMap(root, "suppliers", suppliers);
				LoadMap(root, "supplier_keys", supplierKeys);
				Loaded = parts.Count > 0;
			}
			catch { Loaded = false; }
		}

		private static void LoadMap(Dictionary<string, object> root, string key, Dictionary<string, string> into)
		{
			Dictionary<string, object> m = root.ContainsKey(key) ? root[key] as Dictionary<string, object> : null;
			if (m == null) { return; }
			foreach (KeyValuePair<string, object> e in m) { into[e.Key.ToUpperInvariant()] = Convert.ToString(e.Value); }
		}

		// "main" when every variant uses PSA-RE's main LID layouts, otherwise the alternative family names.
		public static string LayoutOf(List<string> variants)
		{
			List<string> other = new List<string>();
			foreach (string v in variants)
			{
				string l;
				if (layout.TryGetValue(v, out l) && l != "main" && !other.Contains(l)) { other.Add(l); }
			}
			return other.Count == 0 ? "main" : string.Join(", ", other.ToArray());
		}

		public static string SupplierName(string code)
		{
			string n;
			return (code != null && suppliers.TryGetValue(code, out n)) ? n : Txt.F("unknown ({0})", code);
		}

		public static string SupplierKey(string code)
		{
			string k;
			return (code != null && supplierKeys.TryGetValue(code, out k)) ? k : "";
		}

		// Data bytes of a positive KWP answer "61 <lid> ..." (PSA-RE byte 1 = first byte after the LID).
		public static byte[] Payload(string hexAnswer, string lid)
		{
			if (string.IsNullOrEmpty(hexAnswer)) { return null; }
			string h = hexAnswer.ToUpperInvariant();
			int at = h.IndexOf("61" + lid, StringComparison.Ordinal);
			while (at >= 0 && (at % 2) != 0) { at = h.IndexOf("61" + lid, at + 1, StringComparison.Ordinal); }
			if (at < 0) { return null; }
			string d = h.Substring(at + 4);
			int n = d.Length / 2;
			byte[] b = new byte[n];
			for (int i = 0; i < n; i++)
			{
				if (!byte.TryParse(d.Substring(2 * i, 2), System.Globalization.NumberStyles.HexNumber, null, out b[i])) { return null; }
			}
			return b;
		}

		// PSA-RE "a.7-b.0" ranges, 1-based bytes. Returns hex of bytes first..last, or null if too short.
		public static string Bytes(byte[] p, int first, int last)
		{
			if (p == null || p.Length < last) { return null; }
			StringBuilder sb = new StringBuilder();
			for (int i = first - 1; i < last; i++) { sb.Append(p[i].ToString("X2")); }
			return sb.ToString();
		}

		public static string Ascii(byte[] p, int first, int last)
		{
			if (p == null || p.Length < last) { return null; }
			StringBuilder sb = new StringBuilder();
			for (int i = first - 1; i < last; i++) { if (p[i] >= 32 && p[i] < 127) { sb.Append((char)p[i]); } }
			return sb.ToString().Trim();
		}

		// Finds a known 10-digit part number in the hex answer to 21 80 (the BSI sends it as BCD).
		public static string FindPart(string hexAnswer)
		{
			if (string.IsNullOrEmpty(hexAnswer)) { return null; }
			string h = hexAnswer.ToUpperInvariant();
			int at = h.IndexOf("6180");
			if (at < 0) { return null; }
			string data = h.Substring(at + 4);
			foreach (string[] k in Known1007) { if (Aligned(data, k[0])) { return k[0]; } }
			foreach (string pn in parts.Keys) { if (Aligned(data, pn)) { return pn; } }
			return null;
		}

		// BCD bytes start on a byte boundary: only accept matches at an even hex offset.
		private static bool Aligned(string data, string digits)
		{
			int i = data.IndexOf(digits, StringComparison.Ordinal);
			while (i >= 0)
			{
				if ((i % 2) == 0) { return true; }
				i = data.IndexOf(digits, i + 1, StringComparison.Ordinal);
			}
			return false;
		}

		public static List<string> VariantsOf(string part)
		{
			List<string> l;
			return (part != null && parts.TryGetValue(part, out l)) ? l : new List<string>();
		}

		public static string[] Known1007Info(string part)
		{
			foreach (string[] k in Known1007) { if (k[0] == part) { return k; } }
			return null;
		}

		// LIDs that PSA-RE documents for at least one of the given variants.
		public static List<string> LidsFor(List<string> variants)
		{
			List<string> res = new List<string>();
			foreach (KeyValuePair<string, List<string>> e in lidVariants)
			{
				bool hit = false;
				foreach (string pat in e.Value)
				{
					foreach (string v in variants)
					{
						if (pat == v || (pat.EndsWith("*") && v.StartsWith(pat.Substring(0, pat.Length - 1)))) { hit = true; break; }
					}
					if (hit) { break; }
				}
				if (hit) { res.Add(e.Key); }
			}
			res.Sort(StringComparer.Ordinal);
			return res;
		}

		public static string LidName(string lid)
		{
			string n;
			return lidName.TryGetValue(lid, out n) ? n : lid;
		}

		public static string FormatPart(string p)
		{
			return (p != null && p.Length == 10) ? (p.Substring(0, 2) + " " + p.Substring(2, 3) + " " + p.Substring(5, 3) + " " + p.Substring(8, 2)) : (p ?? "");
		}
	}
}
