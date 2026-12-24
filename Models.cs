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
	// Token: 0x02000002 RID: 2
	internal class Opt
	{
		// Token: 0x06000001 RID: 1 RVA: 0x00002050 File Offset: 0x00000250
		public string L(string lang)
		{
			string s = (lang == "fi" && !string.IsNullOrEmpty(this.Fi) && this.Fi != this.En) ? this.Fi : Txt.T(this.En); if (!string.IsNullOrEmpty(s)) { int ci = s.IndexOf(" (CIROCCO", StringComparison.OrdinalIgnoreCase); if (ci >= 0) { s = s.Substring(0, ci); } } return s;
		}

		// Token: 0x04000001 RID: 1
		public string En;

		// Token: 0x04000002 RID: 2
		public string Fi;

		// Token: 0x04000003 RID: 3
		public string Val;
	}
	// Token: 0x02000003 RID: 3
	internal class Field
	{
		// Token: 0x06000003 RID: 3 RVA: 0x00002094 File Offset: 0x00000294
		public string L(string lang)
		{
			string s = (lang == "fi" && !string.IsNullOrEmpty(this.Fi) && this.Fi != this.En) ? this.Fi : Txt.T(this.En); if (!string.IsNullOrEmpty(s)) { int ci = s.IndexOf(" (CIROCCO", StringComparison.OrdinalIgnoreCase); if (ci >= 0) { s = s.Substring(0, ci); } } return s;
		}

		// Token: 0x04000004 RID: 4
		public string En;

		// Token: 0x04000005 RID: 5
		public string Fi;

		// Token: 0x04000006 RID: 6
		public string Desc;

		// Token: 0x04000007 RID: 7
		public string Type;

		// Token: 0x04000008 RID: 8
		public string Mask;

		// Token: 0x04000009 RID: 9
		public int ByteStart;

		// Token: 0x0400000A RID: 10
		public List<Opt> Options = new List<Opt>();

		// Set for values that come from a car pack: shown as text, never edited.
		public CarValue Car;

		// Is this value in the answer?
		public bool Shows(byte[] data, int offset)
		{
			return (this.Car != null) ? this.Car.Cut(data, null) != null : this.ByteStart + offset < data.Length;
		}

		// PSA-RE gives option values as plain numbers ("01") and a mask for where they sit ("04").
		// The field editor expects values already in place ("04"), and treats "bool" as a hex box.
		// Without this, a PSA-RE switch at bit 2 showed as a hex box, and picking an option of a
		// multi-bit setting that doesn't start at bit 0 wrote the wrong bits (01 & 04 = 00).
		// Call once for fields built from PSA-RE data (Classic BSI, mapped zones, BSI2004).
		public void NormalizePsaRe()
		{
			int mask;
			try { mask = Convert.ToInt32(this.Mask ?? "FF", 16); } catch { return; }
			if (mask <= 0) { return; }
			int shift = 0;
			while (((mask >> shift) & 1) == 0) { shift++; }
			int width = mask >> shift;
			if (this.Type == "bool")
			{
				this.Type = "enum";
				if (this.Options.Count < 2)
				{
					this.Options.Clear();
					this.Options.Add(new Opt { En = "Off / Absent", Fi = "Pois / Ei", Val = "00" });
					this.Options.Add(new Opt { En = "On / Present", Fi = "P\u00e4\u00e4ll\u00e4 / On", Val = "01" });
				}
			}
			if (shift == 0 || this.Options.Count == 0) { return; }
			// Only shift if every value fits the unshifted width; otherwise they're already in place.
			foreach (Opt o in this.Options)
			{
				int v;
				try { v = Convert.ToInt32(o.Val, 16); } catch { return; }
				if (v > width) { return; }
			}
			foreach (Opt o in this.Options)
			{
				o.Val = (Convert.ToInt32(o.Val, 16) << shift).ToString("X2");
			}
		}
	}
	// Token: 0x02000004 RID: 4
	internal class Zone
	{
		// Token: 0x0400000B RID: 11
		public string Id;

		// Token: 0x0400000C RID: 12
		private string name;

		public string Name { get { return Txt.T(this.name); } set { this.name = value; } }

		// Token: 0x0400000D RID: 13
		public List<Field> Fields = new List<Field>();
	}
	// Token: 0x02000005 RID: 5
	internal class Module
	{
		// Token: 0x0400000E RID: 14
		public string Id;

		// Token: 0x0400000F RID: 15
		public string Name;

		// Token: 0x04000010 RID: 16
		public string Tx;

		// Token: 0x04000011 RID: 17
		public string Rx;

		// Token: 0x04000012 RID: 18
		public string Key;

		// Token: 0x04000013 RID: 19
		public string Trace;

		// Token: 0x04000014 RID: 20
		public int ByteOffset;

		// Token: 0x04000015 RID: 21
		public bool Verified;

		// Units of a car pack make their zones when they are first needed: the data files are big.
		private List<Zone> zones = new List<Zone>();

		private Func<List<Zone>> zonesFrom;

		public List<Zone> Zones
		{
			get
			{
				Func<List<Zone>> f = this.zonesFrom;
				if (f != null) { this.zones = f(); this.zonesFrom = null; }
				return this.zones;
			}
			set { this.zones = value; this.zonesFrom = null; }
		}

		public void ZonesFrom(Func<List<Zone>> f) { this.zonesFrom = f; }

		// The car pack's unit behind this entry (see MainList.cs), the one that was asked for, and the zones and name
		// the entry had before; null for all others.
		public CarModule Car;

		public CarModule Asked;

		public string OwnName;

		public List<Zone> OwnZones = new List<Zone>();

		// Commands that open and close a diagnostic session, and the positive answer to opening.
		public static string OpenCmd(string id) { return IsKwp2004(id) ? "10C0" : "1003"; }

		public static string OpenOk(string id) { return IsKwp2004(id) ? "50C0" : "5003"; }

		public static string CloseCmd(string id) { return IsKwp2004(id) ? "1081" : "1001"; }

		// True for the KWP2000-on-CAN (AEE2004) modules that use session 10C0 and
		// security 2783/2784 instead of the UDS 1003 / 2703/2704 path. Null-safe.
		public static bool IsKwp2004(string id)
		{
			return id == "BSI2004" || id == "CMB2004" || id == "EMF2004" || id == "RD4_2004" || id == "CLIM_2004" || id == "AAS_2004" || id == "BSM_2004" || id == "MDPLC_2004"
				|| MainList.IsKwp(id);
		}
	}
	// VIN pairing candidate (infotainment / radio unit on one tx:rx pair)
	internal class VinPair
	{
		public string Tx;

		public string Rx;

		public string Label;

		public string ModVin;

		public Module Mod;

		public List<string> Keys = new List<string>();
	}
	// Token: 0x02000012 RID: 18
	internal class ZoneView
	{
		// Token: 0x0400002F RID: 47
		public Zone Zone;

		// Token: 0x04000030 RID: 48
		public byte[] Bytes;

		// Token: 0x04000031 RID: 49
		public string OrigHex;

		// Token: 0x04000032 RID: 50
		public List<Field> Fs = new List<Field>();

		// Token: 0x04000033 RID: 51
		public List<Control> Cs = new List<Control>();

		// Token: 0x04000034 RID: 52
		public TextBox RawBox;

		// Changes not written yet (see FieldEdits): field -> control state, or the typed raw hex.
		public Dictionary<Field, string> Pending = new Dictionary<Field, string>();

		public string PendingRaw;
	}
	// A PSA-RE mapped-zone parameter (index/length/type/label/values). Byte position computed at runtime.
	internal class MappedParam
	{
		public int Index;
		public int Len;
		public string Type;
		public string Label;
		public List<Opt> Values = new List<Opt>();
	}
}
