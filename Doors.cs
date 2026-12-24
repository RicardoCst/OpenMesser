// Peugeot 1007 powered sliding doors: reading, identifying and testing the MDPLC module.
// No user interface here (see UI/DoorForm.cs). Only reads (21xx) are sent, inside a normal session.
// Bit positions: the MDPLC of the full CAN 1007, seen working on a 2009 car (the 807/C8 has another layout). C# 5 / .NET Framework 4. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Text;

namespace ZoneTool
{
	// One value the module reports for both doors, and where its bit sits.
	internal class DoorSignal
	{
		private string name, off, on, hint;
		public string Name { get { return Txt.T(this.name); } }
		public string Record;   // "C0" or "C2"
		public int LeftByte;
		public int RightByte;
		public int Mask;
		public string Off { get { return Txt.T(this.off); } }
		public string On { get { return Txt.T(this.on); } }
		public string Hint { get { return Txt.T(this.hint); } }

		public const int Contact = 2, Motor = 4, SensorPower = 6;

		public static readonly DoorSignal[] All = new DoorSignal[]
		{
			S("Switch: open", "C0", 0, 0x40, "Off", "Pressed", "On only while a switch or handle asks to open."),
			S("Switch: close", "C0", 0, 0x80, "Off", "Pressed", "On only while a switch or handle asks to close. Open and close at once is a fault."),
			S("Door contact", "C0", 0, 0x20, "Shut", "Open", "The \"door open\" contact. Must follow the door. Run the door test to check it."),
			S("Fully open contact", "C0", 0, 0x10, "No", "Yes", "The \"end of opening\" contact. Yes only when the door stands fully open."),
			S("Motor command", "C0", 2, 0x80, "Off", "On", "On only while the motor moves the door."),
			S("Lock release", "C0", 2, 0x20, "Off", "On", "Short pulse when opening starts; easy to miss."),
			S("Position sensor power", "C0", 2, 0x10, "Off", "On", "On while the door is open is normal (seen on the C8)."),
			S("Position signal 1", "C2", 0, 0x08, "Still", "Changed", "Changes while the door moves."),
			S("Position signal 2", "C2", 0, 0x04, "Still", "Changed", "As signal 1, slightly out of step with it.")
		};

		private static DoorSignal S(string name, string rec, int leftByte, int mask, string off, string on, string hint)
		{
			return new DoorSignal { name = name, Record = rec, LeftByte = leftByte, RightByte = leftByte + 1, Mask = mask, off = off, on = on, hint = hint };
		}
	}

	// One reading of records C0 and C2 (C2 may be missing).
	internal class DoorSample
	{
		public DateTime At;
		public byte[] C0;
		public byte[] C2;

		// Null when C0 is missing or not usable.
		public static DoorSample Parse(string c0, string c2, DateTime at)
		{
			byte[] a = Clean(c0);
			if (a == null || a.Length < 4) { return null; }
			byte[] b = Clean(c2);
			return new DoorSample { At = at, C0 = a, C2 = (b != null && b.Length >= 2) ? b : null };
		}

		private static byte[] Clean(string hex)
		{
			if (string.IsNullOrEmpty(hex)) { return null; }
			try { return Hex.ToBytes(hex); } catch (FormatException) { return null; }
		}

		// null = the module didn't send it.
		public bool? Get(int signal, bool right)
		{
			DoorSignal s = DoorSignal.All[signal];
			byte[] d = (s.Record == "C0") ? this.C0 : this.C2;
			int at = right ? s.RightByte : s.LeftByte;
			if (d == null || at >= d.Length) { return null; }
			return (d[at] & s.Mask) != 0;
		}

		public string Raw()
		{
			return "C0=" + Hex.ToStr(this.C0, 4) + " C2=" + ((this.C2 == null) ? "-" : Hex.ToStr(this.C2, 2));
		}

		public static string Word(int signal, bool? v)
		{
			return !v.HasValue ? Txt.T("not sent") : (v.Value ? DoorSignal.All[signal].On : DoorSignal.All[signal].Off);
		}
	}

	// Answer to 21 80 (PSA-RE lids/80.yml, bytes counted from 1 after "61 80").
	internal class DoorIdent
	{
		public string Hardware;
		public string Supplier;
		public string Product;
		public string Software;
		public string Calibration;
		public string DiagIndex;
		public string Raw;

		// 807/C8 part numbers from PSA-RE ("VCAN").
		private static readonly string[] Known = new string[]
		{
			"1400092980", "1400471980", "1400489280", "1400592580", "1400617280", "1400736580", "1400745380", "1400915280", "1401040580"
		};

		// Data after "61 80"; null when it isn't usable.
		public static DoorIdent Parse(string data)
		{
			byte[] p;
			try { p = Hex.ToBytes(data); } catch (FormatException) { return null; }
			if (p.Length < 7) { return null; }
			string sup = Bsi2004Variants.Bytes(p, 6, 7);
			return new DoorIdent
			{
				Raw = Hex.ToStr(p, p.Length),
				Hardware = Part(Bsi2004Variants.Bytes(p, 1, 5)),
				Supplier = Bsi2004Variants.SupplierName(sup),
				Product = Part(Bsi2004Variants.Bytes(p, 8, 12)),
				Software = Bsi2004Variants.Bytes(p, 13, 14),
				Calibration = Bsi2004Variants.Bytes(p, 15, 16),
				DiagIndex = Bsi2004Variants.Bytes(p, 17, 17)
			};
		}

		// A part number is ten decimal digits; all zeros or FF means "not filled in".
		private static string Part(string s)
		{
			if (s == null || s.Length != 10 || s == "0000000000") { return null; }
			foreach (char c in s) { if (c < '0' || c > '9') { return null; } }
			return s;
		}

		// The number that identifies the module version (PSA-RE uses the product reference).
		public string Ref { get { return this.Product ?? this.Hardware; } }

		// "V1_1".."V1_9" when PSA-RE lists the part, else null.
		public string KnownAs()
		{
			for (int i = 0; i < Known.Length; i++)
			{
				if (Known[i] == this.Product) { return "V1_" + (i + 1); }
			}
			return null;
		}

		public string Trust()
		{
			string k = this.KnownAs();
			if (k != null) { return Txt.F("This is a module of the 807/C8 ({0}). The names in this window are for the 1007's module and don't all fit it.", k); }
			if (this.Ref == null) { return Txt.T("The part number could not be read, so the names in this window are unconfirmed for this module."); }
			CarPack p1007 = Cars.Find("A0");
			CarModule m = (p1007 != null && p1007.Private) ? p1007.Find("MDPLC") : null;
			foreach (string p in new string[] { this.Hardware, this.Product })
			{
				if (m != null && p != null && m.Layouts.Exists(delegate(CarLayout l) { return l.Parts.Contains(p); })) { return Txt.T("This part number belongs to the 1007, so the names in this window were made for it."); }
			}
			return Txt.F("{0} The names in this window most likely fit, but run the door test to check.", (m != null) ? Txt.T("This part number isn't in the 1007's pack.") : Txt.T("This part number is not one that was checked."));
		}

		public string Short()
		{
			return Txt.F("part {0}, hardware {1}, supplier {2}, software {3}, calibration {4}", Fmt(this.Product), Fmt(this.Hardware), this.Supplier, this.Software ?? "?", this.Calibration ?? "?");
		}

		public static string Fmt(string part) { return (part == null) ? Txt.T("(not given)") : Bsi2004Variants.FormatPart(part); }
	}

	// Reads the door module until stopped.
	internal class DoorReader : LiveReader<DoorSample>
	{
		private readonly Module mod;
		private DoorIdent ident;

		public DoorReader(ITransport tr, Module mod) : base(tr, mod.Tx, mod.Rx, Module.CloseCmd(mod.Id)) { this.mod = mod; }

		public DoorIdent Ident { get { lock (this.Gate) { return this.ident; } } }

		private bool Open(out string answer) { return this.OpenSession(Module.OpenCmd(this.mod.Id), Module.OpenOk(this.mod.Id), out answer); }

		protected override string Work()
		{
			string a;
			if (!this.Open(out a))
			{
				return (a.Length == 0)
					? Txt.T("The door module doesn't answer. Is the ignition on?")
					: Txt.F("The door module refused to start a session ({0}).", a);
			}
			string id = ProtocolCore.ReadZone(this.Tr, "80", 1500);
			DoorIdent di = (id == null) ? null : DoorIdent.Parse(id);
			lock (this.Gate) { this.ident = di; }
			int misses = 0, noC2 = 0;
			bool reopened = false;
			while (!this.Stopping)
			{
				string c0 = ProtocolCore.ReadZone(this.Tr, "C0", 400);
				DateTime at = DateTime.Now;
				// A module without C2 would cost a timeout on every round: stop asking after 3 misses.
				string c2 = (c0 == null || noC2 >= 3) ? null : ProtocolCore.ReadZone(this.Tr, "C2", 400);
				if (c0 != null && noC2 < 3) { noC2 = (c2 == null) ? noC2 + 1 : 0; }
				DoorSample s = DoorSample.Parse(c0, c2, at);
				if (s != null)
				{
					misses = 0;
					reopened = false;
					this.Add(s);
				}
				else if (++misses >= 5)
				{
					if (reopened || !this.Open(out a)) { return Txt.T("The door module stopped answering."); }
					reopened = true;
					misses = 0;
				}
				this.Pause(this.PauseMs);
			}
			return "";
		}
	}

	// Counts and describes changes between samples.
	internal class DoorChanges
	{
		public readonly int[,] Count = new int[DoorSignal.All.Length, 2];
		private DoorSample last;

		// Text per change since the previous sample. The two position signals are only counted: while
		// a door moves they switch faster than the app reads.
		public List<string> Add(DoorSample s)
		{
			List<string> r = new List<string>();
			if (this.last != null)
			{
				for (int i = 0; i < DoorSignal.All.Length; i++)
				{
					for (int side = 0; side < 2; side++)
					{
						bool? a = this.last.Get(i, side == 1), b = s.Get(i, side == 1);
						if (!a.HasValue || !b.HasValue || a.Value == b.Value) { continue; }
						this.Count[i, side]++;
						if (DoorSignal.All[i].Record == "C0")
						{
							r.Add(((side == 1) ? Txt.T("Right ") : Txt.T("Left ")) + DoorSignal.All[i].Name.ToLowerInvariant() + ": " + DoorSample.Word(i, b));
						}
					}
				}
			}
			this.last = s;
			return r;
		}
	}

	// The guided test: does each door contact follow its door, and which state means "shut"?
	internal class DoorTest
	{
		public const int PerStep = 10;

		public static readonly string[] Steps = new string[]
		{
			"Shut both doors completely.",
			"Open only the LEFT door completely. Keep the right door shut.",
			"Shut the left door again, then open only the RIGHT door completely."
		};

		private readonly List<DoorSample>[] rec = new List<DoorSample>[3];

		// false = off means shut (what is expected), true = the other way round, null = not learned.
		public bool? ShutIsActive;
		public string Verdict = "";

		public bool Has(int step) { return this.rec[step] != null; }

		public bool Done { get { return this.Has(0) && this.Has(1) && this.Has(2); } }

		// Empty when the step was accepted, otherwise what to do.
		public string Record(int step, List<DoorSample> s)
		{
			if (s.Count < PerStep) { return Txt.T("Not enough answers from the module. Try this step again."); }
			for (int side = 0; side < 2; side++)
			{
				bool r = side == 1;
				string door = r ? Txt.T("right") : Txt.T("left");
				foreach (DoorSample x in s)
				{
					if (x.Get(DoorSignal.Motor, r) == true) { return Txt.F("The {0} door is still moving. Wait until it stands still, then record again.", door); }
					if (x.Get(DoorSignal.Contact, r) != s[0].Get(DoorSignal.Contact, r))
					{
						return Txt.F("The {0} door contact changed while recording. Let the door stand still and record again. If it keeps doing this, the contact itself may be bad.", door);
					}
				}
			}
			this.rec[step] = s;
			if (this.Done) { this.Judge(); }
			return "";
		}

		private bool L(int step) { return this.rec[step][0].Get(DoorSignal.Contact, false) == true; }

		private bool R(int step) { return this.rec[step][0].Get(DoorSignal.Contact, true) == true; }

		private void Judge()
		{
			this.ShutIsActive = null;
			bool l0 = this.L(0), l1 = this.L(1), l2 = this.L(2), r0 = this.R(0), r1 = this.R(1), r2 = this.R(2);
			bool leftOk = l0 == l2 && l1 != l0;
			bool rightOk = r0 == r1 && r2 != r0;
			if (leftOk && rightOk && l0 == r0)
			{
				this.ShutIsActive = l0;
				this.Verdict = Txt.F("Both door contacts follow their door. {0}", l0 ? Txt.T("On this module they work the other way round than expected: ON means shut. The app now shows them the right way.") : Txt.T("On means open, as expected."));
			}
			else if (leftOk && rightOk)
			{
				this.Verdict = Txt.F("Both contacts change, but in opposite ways: shut is {0} on the left and {1} on the right. That is unexpected, so nothing was learned.", Word(l0), Word(r0));
			}
			else if (l0 == l1 && l2 != l0 && r0 == r2 && r1 != r0)
			{
				this.Verdict = Txt.T("The LEFT contact changed when the right door was opened, and the other way round. Either the steps were mixed up, or left and right are swapped on this car. Repeat the test to find out.");
			}
			else if (leftOk || rightOk)
			{
				this.Verdict = Txt.F("Only the {0} contact followed its door (shut = {1}). The {2} one did not: that door may not have been fully shut or open, or its door contact, the contacts in the door opening or the wiring may be at fault. Repeat the test before replacing anything.", leftOk ? Txt.T("left") : Txt.T("right"), Word(leftOk ? l0 : r0), leftOk ? Txt.T("right") : Txt.T("left"));
			}
			else if (l0 == l1 && l1 == l2 && r0 == r1 && r1 == r2)
			{
				this.Verdict = Txt.T("Neither door contact changed.");
			}
			else
			{
				this.Verdict = Txt.T("The door contacts changed, but not in step with the doors. Repeat the test.");
			}
		}

		private static string Word(bool v) { return v ? Txt.T("on") : Txt.T("off"); }

		private string Say(int k, bool? v) { return (k == DoorSignal.Contact && v.HasValue) ? DoorMemory.DoorWord(v.Value, this.ShutIsActive) : DoorSample.Word(k, v); }

		public string Report(DoorIdent id, string source)
		{
			StringBuilder sb = new StringBuilder();
			sb.AppendLine(Txt.F("Sliding door test, {0}, {1}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), source));
			sb.AppendLine(Txt.F("Module: {0}", (id == null) ? Txt.T("not identified") : id.Short()));
			if (id != null) { sb.AppendLine(Txt.F("Record 80: {0}", id.Raw)); }
			for (int i = 0; i < 3; i++)
			{
				sb.AppendLine();
				sb.AppendLine(Txt.F("Step {0}: {1}", i + 1, Txt.T(Steps[i])));
				if (this.rec[i] == null) { sb.AppendLine(Txt.T("  not recorded")); continue; }
				DoorSample s = this.rec[i][this.rec[i].Count - 1];
				sb.AppendLine("  " + s.Raw());
				for (int k = 0; k < DoorSignal.All.Length; k++)
				{
					sb.AppendLine(Txt.F("  {0}left {1}right {2}", DoorSignal.All[k].Name.PadRight(24), this.Say(k, s.Get(k, false)).PadRight(10), this.Say(k, s.Get(k, true))));
				}
			}
			sb.AppendLine();
			sb.AppendLine(Txt.F("Result: {0}", this.Done ? this.Verdict : Txt.T("test not finished")));
			return sb.ToString();
		}
	}

	// Remembers, per module part number, which door contact state the door test found to be "shut".
	internal static class DoorMemory
	{
		// "9664180580:1" = on means shut, ":0" = off means shut.
		public static bool? ShutIsActive(string stored, string part)
		{
			if (string.IsNullOrEmpty(stored) || string.IsNullOrEmpty(part)) { return null; }
			if (stored == part + ":1") { return true; }
			if (stored == part + ":0") { return false; }
			return null;
		}

		public static string Store(string part, bool shutIsActive) { return part + (shutIsActive ? ":1" : ":0"); }

		// Normally on = open. A door test that found the opposite wins.
		public static string DoorWord(bool on, bool? shutIsActive)
		{
			return Txt.T(Contact(on, shutIsActive));
		}

		private static string Contact(bool on, bool? shutIsActive) { return (on == (shutIsActive ?? false)) ? Shut : Open; }

		private const string Shut = "Shut", Open = "Open";

		// Puts the learned meaning on the two door contact rows of the ECU list, or takes it off again.
		public static void Label(Module mod, bool? shutIsActive)
		{
			foreach (Zone z in mod.Zones)
			{
				if (z.Id != "C0") { continue; }
				foreach (Field f in z.Fields)
				{
					if (f.Mask != "20" || f.ByteStart > 1 || f.Options.Count != 2) { continue; }
					f.Options[0].En = f.Options[0].Fi = Contact(false, shutIsActive);
					f.Options[1].En = f.Options[1].Fi = Contact(true, shutIsActive);
				}
			}
		}
	}
}
