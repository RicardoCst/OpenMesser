// Peugeot 1007 and other 2004-era BSIs: watching the central locking and testing why it relocks.
// No user interface here (see UI/LockForm.cs). Only reads are sent (21xx and the parameter table 35),
// inside a normal session; nothing here can lock or unlock a car.
// Names and indexes: PSA-RE diag/AEE2004.full/BSI lids C8, C7 and B2 (Apache-2.0). C# 5 / .NET 4. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Text;

namespace ZoneTool
{
	// One value of BSI record C8 that has to do with locking.
	internal class LockSignal
	{
		public const int LockOrder = 5, UnlockOrder = 6, Thermal = 31, Status = 38, RightInfo2 = 45, LeftInfo2 = 46,
			RemoteUnknown = 58, RemoteKnown = 59, Reason = 63, RightInfo3 = 64, LeftInfo3 = 65, CutOff = 69, Reason2 = 76,
			InsideButton = 80, MaybeKeyLock = 18, MaybeKnobLock = 21;

		public int Index;
		public string Name;

		// Shown in the window in three columns. On the 1007 the two sliding doors are the BSI's front doors.
		public static readonly LockSignal[][] Columns = new LockSignal[][]
		{
			new LockSignal[]
			{
				S(RemoteKnown, "Remote recognised"), S(RemoteUnknown, "Unknown remote heard"), S(60, "Remote button 1"), S(61, "Remote button 2"),
				S(66, "Remote button 3"), S(67, "Remote button 4"), S(62, "Remote long press"), S(InsideButton, "Inside lock button"), S(68, "Key position"),
				S(Reason, "Reason for locking"), S(Reason2, "Reason for locking (2)")
			},
			new LockSignal[]
			{
				S(LockOrder, "LOCK order"), S(UnlockOrder, "UNLOCK order"), S(7, "Deadlock order, front"), S(47, "Deadlock order, rear"), S(77, "Driver's door order"),
				S(Status, "Locking status"), S(LeftInfo2, "Left lock, info 2"), S(LeftInfo3, "Left lock, info 3"), S(RightInfo2, "Right lock, info 2"),
				S(RightInfo3, "Right lock, info 3"), S(CutOff, "Lock supply cut-off")
			},
			new LockSignal[]
			{
				S(Thermal, "Lock overheat pause"), S(12, "Left door"), S(11, "Right door"), S(10, "Rear left door"), S(9, "Rear right door"), S(4, "Boot"),
				S(83, "Boot lock, info 2"), S(82, "Boot lock, info 3"), S(3, "Bonnet"), S(32, "Fuel flap"), S(8, "Boot opening order")
			}
		};

		// PSA-RE has no name for these on the 1007's BSI family. It does name them on the related M59/T3 family.
		private static readonly Dictionary<int, string> maybe = new Dictionary<int, string>
		{
			{ MaybeKeyLock, "lock request by key" }, { 19, "lock request by remote" }, { 20, "lock request by inside button" }, { MaybeKnobLock, "lock request by locking knob" },
			{ 22, "unlock request by remote" }, { 23, "unlock request by key" }, { 24, "unlock request by locking knob" }, { 25, "deadlock request by key" }, { 26, "deadlock request by remote" }
		};

		private static readonly Dictionary<int, string> names = MakeNames();

		private static LockSignal S(int index, string name) { return new LockSignal { Index = index, Name = name }; }

		private static Dictionary<int, string> MakeNames()
		{
			Dictionary<int, string> r = new Dictionary<int, string>();
			foreach (LockSignal[] col in Columns) { foreach (LockSignal s in col) { r[s.Index] = s.Name; } }
			return r;
		}

		public static bool Unnamed(MappedParam p) { return p.Label.StartsWith("CONFIG FLAG"); }

		public static string NameOf(MappedParam p)
		{
			string n;
			if (names.TryGetValue(p.Index, out n)) { return n; }
			if (maybe.TryGetValue(p.Index, out n)) { return "Unnamed value " + p.Index + " (perhaps " + n + ")"; }
			return Unnamed(p) ? ("Unnamed value " + p.Index) : Plain(p.Label);
		}

		// PSA-RE's wording is long: "High frequency remote control: press on button 1".
		public static string Plain(string s) { return s.Replace("High frequency remote control", "Remote").Replace("high frequency remote control", "remote"); }

		// "Active", "Yes", "3 (no name known)" ...
		public static string Word(MappedParam p, int? v)
		{
			if (!v.HasValue) { return "not sent"; }
			if (p.Label.StartsWith("Number of high frequency")) { return v.Value.ToString(); }
			foreach (Opt o in p.Values)
			{
				int n;
				if (!int.TryParse(o.Val, System.Globalization.NumberStyles.HexNumber, null, out n) || n != v.Value) { continue; }
				string w = (o.En == "NO") ? "No" : Plain(o.En);
				return (p.Len >= 8) ? (v.Value + " (" + w + ")") : w;
			}
			return v.Value + ((p.Len >= 8 && !Unnamed(p)) ? " (no name known)" : "");
		}
	}

	internal class LockSample
	{
		public DateTime At;
		public byte[] Raw;
		public MappedLayout Layout;

		public int? Get(int index) { return this.Layout.Get(this.Raw, index); }

		public bool On(int index) { return this.Get(index) == 1; }
	}

	// What was read once at the start: which BSI it is, its table, and the remote and option settings.
	internal class LockBsi
	{
		public string Part;
		public string Supplier = "?";
		public List<string> Variants = new List<string>();
		public MappedLayout C8;
		public int C8Bytes = -1;
		public MappedLayout C7;
		public byte[] C7Raw;
		public MappedLayout B2;
		public byte[] B2Raw;

		private static readonly int[] RemoteRows = new int[] { 16, 4, 6, 8, 10, 12, 20, 35 };
		private static readonly int[] OptionRows = new int[] { 41, 62, 165, 107, 175, 176 };

		public void Identify(string answer80)
		{
			byte[] p = Bsi2004Variants.Payload(answer80, "80");
			this.Part = Bsi2004Variants.Bytes(p, 1, 5) ?? Bsi2004Variants.FindPart(answer80);
			this.Supplier = Bsi2004Variants.SupplierName(Bsi2004Variants.Bytes(p, 6, 7));
			this.Variants = (this.Part == null) ? new List<string>() : Bsi2004Variants.VariantsOf(this.Part);
		}

		// False for the M59/T3 family, where PSA-RE gives these records another layout.
		public bool LayoutFits { get { return this.Variants.Count == 0 || Bsi2004Variants.LayoutOf(this.Variants) == "main"; } }

		public string Short() { return "BSI part " + ((this.Part == null) ? "(not read)" : Bsi2004Variants.FormatPart(this.Part)) + ", supplier " + this.Supplier; }

		// "" when the record is as long as the BSI's table says.
		public string LengthProblem()
		{
			if (this.C8 == null || this.C8Bytes < 0) { return ""; }
			if (this.C8.UnknownIndex >= 0)
			{
				return "The BSI's table holds value " + this.C8.UnknownIndex + ", whose size is unknown. Values after it can't be shown.";
			}
			return (this.C8Bytes == this.C8.ByteCount) ? "" :
				("Record C8 has " + this.C8Bytes + " bytes but the BSI's table adds up to " + this.C8.ByteCount + ". The values may be shifted, so don't trust them until this is explained.");
		}

		public string Describe()
		{
			StringBuilder sb = new StringBuilder();
			sb.AppendLine(this.Short());
			string[] k = Bsi2004Variants.Known1007Info(this.Part ?? "");
			if (k != null) { sb.AppendLine("Sold for the 1007 (" + k[1] + ")."); }
			sb.AppendLine((this.Variants.Count == 0)
				? "PSA-RE doesn't list this part, so the names in this window are unconfirmed for this BSI."
				: ("PSA-RE variants: " + string.Join(", ", this.Variants.ToArray())));
			if (this.C8 != null)
			{
				string bad = this.LengthProblem();
				sb.AppendLine("Record C8 (locking): " + this.C8.Items.Count + " values, " + this.C8Bytes + " bytes. " + ((bad.Length > 0) ? bad : "The length matches the BSI's own table."));
			}
			Rows(sb, "REMOTE AND KEYS (record C7, read once at the start)", this.C7, this.C7Raw, RemoteRows);
			Rows(sb, "LOCKING SETTINGS (record B2, read once at the start)", this.B2, this.B2Raw, OptionRows);
			return sb.ToString();
		}

		private static void Rows(StringBuilder sb, string title, MappedLayout lay, byte[] raw, int[] rows)
		{
			sb.AppendLine();
			sb.AppendLine(title);
			int n = 0;
			foreach (int i in rows)
			{
				if (lay == null || raw == null || !lay.Has(i)) { continue; }
				MappedParam p = lay.Find(i).Param;
				sb.AppendLine("  " + LockSignal.Plain(p.Label) + ": " + LockSignal.Word(p, lay.Get(raw, i)));
				n++;
			}
			if (n == 0) { sb.AppendLine("  not sent by this BSI"); }
		}
	}

	// Reads the BSI's locking record until stopped.
	internal class LockReader : LiveReader<LockSample>
	{
		public const string Tx = "752", Rx = "652";

		private LockBsi bsi;

		// Wait between attempts to get a lost BSI back.
		public int RetryMs = 1000;

		public LockReader(ITransport tr) : base(tr, Tx, Rx, "1081") { this.PauseMs = 5; }

		public LockBsi Bsi { get { lock (this.Gate) { return this.bsi; } } }

		private bool Open(out string answer) { return this.OpenSession("10C0", "50C0", out answer); }

		private string Send(string cmd) { return this.Tr.Send(cmd, null, 1500); }

		private byte[] Read(string record, int ms)
		{
			string s = ProtocolCore.ReadZone(this.Tr, record, ms);
			try { return string.IsNullOrEmpty(s) ? null : Hex.ToBytes(s); } catch (FormatException) { return null; }
		}

		private static MappedLayout Layout(string record, Dictionary<int, List<int>> table)
		{
			List<int> present;
			List<MappedParam> defs;
			int nibble = Convert.ToInt32(record.Substring(1), 16);
			return (table.TryGetValue(nibble, out present) && present.Count > 0 && Data.MappedParams.TryGetValue(record, out defs))
				? MappedLayout.Build(defs, present) : null;
		}

		protected override string Work()
		{
			string a;
			if (!this.Open(out a))
			{
				return (a.Length == 0) ? "The BSI doesn't answer. Is the ignition on?" : "The BSI refused to start a session (" + a + ").";
			}
			LockBsi b = new LockBsi();
			b.Identify(this.Tr.Send("2180", new string[] { "6180", "7F21" }, 1500) ?? "");
			if (!b.LayoutFits) { return b.Short() + " belongs to a family with another record layout, so its locking values can't be shown."; }
			Dictionary<int, List<int>> t = MappedLayout.ReadTable(this.Send, "C0");
			if (t.Count == 0) { return "The BSI didn't give its parameter table, so its locking values can't be decoded."; }
			b.C8 = Layout("C8", t);
			if (b.C8 == null) { return "This BSI's table has no locking record (C8)."; }
			b.C7 = Layout("C7", t);
			if (b.C7 != null) { b.C7Raw = this.Read("C7", 1500); }
			b.B2 = Layout("B2", MappedLayout.ReadTable(this.Send, "B0"));
			if (b.B2 != null) { b.B2Raw = this.Read("B2", 1500); }
			byte[] first = this.Read("C8", 1500);
			if (first == null) { return "The BSI didn't send its locking record (C8)."; }
			b.C8Bytes = first.Length;
			lock (this.Gate) { this.bsi = b; }
			int misses = 0;
			while (!this.Stopping)
			{
				DateTime at = DateTime.Now;
				byte[] d = this.Read("C8", 400);
				if (d != null)
				{
					misses = 0;
					this.Add(new LockSample { At = at, Raw = d, Layout = b.C8 });
				}
				else if (++misses >= 3)
				{
					// The BSI may drop the session when the ignition goes off: try to get it back for a while.
					bool back = false;
					for (int i = 0; i < 8 && !back && !this.Stopping; i++)
					{
						if (i > 0) { this.Pause(this.RetryMs); }
						back = this.Open(out a);
					}
					if (!back) { return this.Stopping ? "" : "The BSI stopped answering. It may have gone to sleep with the ignition off."; }
					misses = 0;
				}
				this.Pause(this.PauseMs);
			}
			return "";
		}
	}

	// Describes what changes between samples.
	internal class LockChanges
	{
		private const int MuteAfter = 20;

		private readonly Dictionary<int, int> count = new Dictionary<int, int>();
		private LockSample last;

		public List<string> Add(LockSample s)
		{
			List<string> r = new List<string>();
			if (this.last != null)
			{
				double gap = (s.At - this.last.At).TotalSeconds;
				if (gap > 1.5) { r.Add("(no readings for " + gap.ToString("0.0") + " s)"); }
				foreach (MappedLayout.Item it in s.Layout.Items)
				{
					int i = it.Param.Index;
					int? b = s.Get(i);
					if (!b.HasValue || b == this.last.Get(i)) { continue; }
					int n;
					this.count.TryGetValue(i, out n);
					this.count[i] = ++n;
					// An unnamed value that keeps changing is a counter or a measurement: it would hide the rest.
					if (LockSignal.Unnamed(it.Param) && n > MuteAfter) { continue; }
					r.Add(LockSignal.NameOf(it.Param) + ": " + LockSignal.Word(it.Param, b));
				}
			}
			this.last = s;
			return r;
		}
	}

	// One unlock order, and what followed it.
	internal class LockAttempt
	{
		public DateTime Unlock;
		public DateTime? Relock;
		public bool LeftMoved;
		public bool RightMoved;

		// The "lock request by key / knob" values, which would mean a lock itself asked for locking.
		public bool KeyRequest;
		public int? ReasonAfter;

		// Splits a recording at every unlock order.
		public static List<LockAttempt> Find(List<LockSample> s)
		{
			List<LockAttempt> r = new List<LockAttempt>();
			LockAttempt cur = null;
			LockSample before = null;
			for (int i = 0; i < s.Count; i++)
			{
				LockSample p = (i > 0) ? s[i - 1] : s[i];
				if (s[i].On(LockSignal.UnlockOrder) && (i == 0 || !p.On(LockSignal.UnlockOrder)))
				{
					cur = new LockAttempt { Unlock = s[i].At };
					before = p;
					r.Add(cur);
				}
				if (cur == null) { continue; }
				if (cur.Relock.HasValue)
				{
					// The reason can arrive a moment after the order.
					if ((s[i].At - cur.Relock.Value).TotalSeconds < 1) { cur.ReasonAfter = s[i].Get(LockSignal.Reason) ?? s[i].Get(LockSignal.Reason2); }
					continue;
				}
				if (Rises(p, s[i], LockSignal.MaybeKeyLock) || Rises(p, s[i], LockSignal.MaybeKnobLock)) { cur.KeyRequest = true; }
				if (Rises(p, s[i], LockSignal.LockOrder))
				{
					cur.Relock = s[i].At;
					cur.ReasonAfter = s[i].Get(LockSignal.Reason) ?? s[i].Get(LockSignal.Reason2);
					continue;
				}
				cur.LeftMoved |= Differs(before, s[i], LockSignal.LeftInfo2, LockSignal.LeftInfo3);
				cur.RightMoved |= Differs(before, s[i], LockSignal.RightInfo2, LockSignal.RightInfo3);
			}
			return r;
		}

		// A recording taken as one unlock: the key can move a lock without any order from the BSI.
		public static LockAttempt Whole(List<LockSample> s)
		{
			LockAttempt r = new LockAttempt { Unlock = s[0].At };
			foreach (LockSample x in s)
			{
				r.LeftMoved |= Differs(s[0], x, LockSignal.LeftInfo2, LockSignal.LeftInfo3);
				r.RightMoved |= Differs(s[0], x, LockSignal.RightInfo2, LockSignal.RightInfo3);
			}
			return r;
		}

		private static bool Rises(LockSample a, LockSample b, int i) { return b.On(i) && a.Get(i) == 0; }

		private static bool Differs(LockSample a, LockSample b, int i, int k) { return a.Get(i) != b.Get(i) || a.Get(k) != b.Get(k); }
	}

	// The guided test. The user acts on the car and says after each step whether it ended locked or unlocked.
	internal class LockTest
	{
		public const int MinSamples = 10;
		public const int StepLock = 0, StepRemote = 1, StepKey = 2, StepRepeat = 3, StepInside = 4;

		public static readonly string[] Steps = new string[]
		{
			"Lock the car with the remote, one press.",
			"Press UNLOCK on the remote once. Don't open a door. Wait 5 seconds.",
			"Car locked? Then unlock it with the key in the LEFT door, the way that works.",
			"Car locked? Then press UNLOCK on the remote until it stays unlocked, 5 seconds apart.",
			"Unlocked, doors shut: ignition on, then off. Then press the inside lock button once."
		};

		private readonly List<LockSample>[] rec = new List<LockSample>[5];
		private readonly List<LockAttempt>[] tries = new List<LockAttempt>[5];
		private readonly bool[] unlocked = new bool[5];

		public bool Has(int step) { return this.rec[step] != null; }

		public List<LockAttempt> Tries(int step) { return this.tries[step]; }

		// Empty when the step was accepted, otherwise what to do.
		public string Record(int step, List<LockSample> s, bool endedUnlocked)
		{
			if (s.Count < MinSamples) { return "Not enough answers from the BSI during this step. Try it again."; }
			this.rec[step] = s;
			this.tries[step] = LockAttempt.Find(s);
			this.unlocked[step] = endedUnlocked;
			return "";
		}

		private bool Seen(int index, params int[] steps)
		{
			foreach (int k in steps)
			{
				if (this.rec[k] != null && this.rec[k].Exists(delegate(LockSample x) { return x.On(index); })) { return true; }
			}
			return false;
		}

		// What the recordings say, most important first. The last line is always the caution.
		public List<string> Findings()
		{
			List<string> r = new List<string>();
			int[] all = new int[] { 0, 1, 2, 3, 4 }, remote = new int[] { StepRemote, StepRepeat };
			if (this.Seen(LockSignal.CutOff, all))
			{
				r.Add("The BSI reports a FAULT on the cut-off that supplies the lock motors. Look at that first: its fuse, relay and wiring.");
			}
			if (this.Seen(LockSignal.Thermal, all))
			{
				r.Add("The BSI paused the locks because they were used too often (overheat protection). While that lasts it ignores commands. Leave the car alone for a while, then repeat the test.");
			}
			if (this.Seen(LockSignal.RemoteUnknown, 0, 1, 3) && !this.Seen(LockSignal.RemoteKnown, 0, 1, 3))
			{
				r.Add("The BSI heard a remote but didn't recognise it. Resynchronise the remote (see the last page), then repeat the test.");
			}
			if (this.rec[StepRemote] == null && this.rec[StepRepeat] == null)
			{
				r.Add("Record step 2 or 4: without an unlock by remote there is nothing to judge.");
			}
			else { this.JudgeRemote(r, remote); }
			this.JudgeInside(r);
			r.Add("This is what the recorded values suggest, not Peugeot's own test. Check the suspected part before you buy anything.");
			return r;
		}

		private void JudgeRemote(List<string> r, int[] remote)
		{
			List<LockAttempt> failed = new List<LockAttempt>(), good = new List<LockAttempt>();
			LockSample any = null;
			bool endedUnlocked = false;
			foreach (int k in remote)
			{
				if (this.rec[k] == null) { continue; }
				any = this.rec[k][0];
				endedUnlocked |= this.unlocked[k];
				for (int i = 0; i < this.tries[k].Count; i++)
				{
					LockAttempt a = this.tries[k][i];
					// Pressing again means the try before it didn't last, also when the app missed the lock order.
					bool last = i == this.tries[k].Count - 1;
					if (a.Relock.HasValue || !last || !this.unlocked[k]) { failed.Add(a); } else { good.Add(a); }
				}
			}
			if (this.rec[StepKey] != null && this.unlocked[StepKey]) { good.Add(LockAttempt.Whole(this.rec[StepKey])); }
			if (!any.Layout.Has(LockSignal.UnlockOrder)) { r.Add("This BSI doesn't send its lock and unlock orders, so the test can't tell who relocks the car."); return; }
			if (!this.AnyTry(remote))
			{
				r.Add(endedUnlocked
					? "The car unlocked, but the app saw no unlock order. The order was probably too short to catch, so this can't be judged. Repeat the step."
					: "The app saw no unlock order after the remote. Either the BSI refused the command, the remote wasn't heard, or the order was too short to catch. Repeat the step once to be sure.");
				return;
			}
			if (failed.Count == 0)
			{
				r.Add("The remote unlock worked during the test, so the fault didn't show. Repeat the test when it does.");
				return;
			}

			List<double> delay = new List<double>();
			int left = 0, right = 0, key = 0;
			foreach (LockAttempt a in failed)
			{
				if (a.Relock.HasValue) { delay.Add((a.Relock.Value - a.Unlock).TotalSeconds); }
				if (a.LeftMoved) { left++; }
				if (a.RightMoved) { right++; }
				if (a.KeyRequest) { key++; }
			}
			delay.Sort();
			r.Add((delay.Count > 0)
				? ("The BSI ordered the unlock and then ordered the car to LOCK again, about " + delay[delay.Count / 2].ToString("0.0") + " s later (" + delay.Count + " of " + failed.Count + " failed tries). So the BSI itself orders the relock; a lock is not just springing back.")
				: "The BSI ordered the unlock and the app saw no lock order after it, yet the car stayed locked. That points at the locks not moving, more than at the BSI.");
			bool hasL = any.Layout.Has(LockSignal.LeftInfo2) || any.Layout.Has(LockSignal.LeftInfo3);
			bool hasR = any.Layout.Has(LockSignal.RightInfo2) || any.Layout.Has(LockSignal.RightInfo3);
			if (!hasL || !hasR)
			{
				r.Add("This BSI doesn't report the position of " + ((hasL || hasR) ? ("the " + (hasL ? "right" : "left") + " lock") : "the two door locks") + ", so the test can't name the lock at fault. Listen at each door for the one that doesn't click.");
			}
			else if ((left == 0) != (right == 0))
			{
				bool rightBad = right == 0;
				string bad = rightBad ? "RIGHT" : "LEFT";
				bool provenOk = good.Exists(delegate(LockAttempt g) { return rightBad ? g.RightMoved : g.LeftMoved; });
				r.Add("The " + bad + " lock never reported a change in the failed tries, while the other one did. That makes the " + bad.ToLowerInvariant()
					+ " door the suspect: its lock (or the position switch in it), its locking actuator, the contact plates of that door, or its wiring."
					+ (provenOk ? " In an unlock that worked, it did report a change. So its switch can work, and the lock is more likely sticking or making poor contact." : ""));
			}
			else if (left == 0)
			{
				bool some = good.Exists(delegate(LockAttempt g) { return g.LeftMoved || g.RightMoved; });
				r.Add(some
					? "Neither door lock reported a change in the failed tries, but one did in an unlock that worked. So neither lock moves on the failed orders: look at what the two share, such as the supply, fuse and relay, and a weak battery."
					: "Neither door lock ever reported a change. Either both locks don't move, or this BSI doesn't use these values. Listen whether the doors click.");
			}
			else
			{
				r.Add("Both door locks reported a change at least once in the failed tries (left " + left + ", right " + right + " of " + failed.Count + "). A lock that reports the wrong end position, or the boot lock, is then more likely than a lock that doesn't move. Compare the timelines below.");
			}
			if (key > 0)
			{
				r.Add("In " + key + " failed tries a value came on that a related Peugeot BSI calls \"lock request by key\" or \"by locking knob\". If the name also holds for this car, a lock's own switch is telling the BSI to lock.");
			}
			LockAttempt why = failed.Find(delegate(LockAttempt a) { return a.Relock.HasValue && a.ReasonAfter.HasValue; });
			if (why != null)
			{
				r.Add("Reason for locking that the BSI gave after the relock: " + why.ReasonAfter.Value + ((why.ReasonAfter.Value == 1) ? " (remote)." : ((why.ReasonAfter.Value == 0) ? " (none given)." : " (no public name for this number).")));
			}
		}

		private bool AnyTry(int[] steps)
		{
			foreach (int k in steps) { if (this.tries[k] != null && this.tries[k].Count > 0) { return true; } }
			return false;
		}

		private void JudgeInside(List<string> r)
		{
			List<LockSample> s = this.rec[StepInside];
			if (s == null || !s[0].Layout.Has(LockSignal.InsideButton)) { return; }
			bool pressed = this.Seen(LockSignal.InsideButton, StepInside);
			bool ordered = s.Exists(delegate(LockSample x) { return x.On(LockSignal.LockOrder) || x.On(LockSignal.UnlockOrder); });
			r.Add(!pressed
				? "The BSI didn't see the inside lock button. Either the press was too short to catch, or the button, its wiring or its plug is at fault."
				: (ordered
					? "The BSI saw the inside lock button and gave the locks an order, so the button works."
					: "The BSI saw the inside lock button but gave no order. That is normal while it believes the car was locked from outside, so the button itself works."));
		}

		public string Report(LockBsi bsi, string source)
		{
			StringBuilder sb = new StringBuilder();
			sb.AppendLine("Locking test, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ", " + source);
			sb.AppendLine();
			sb.AppendLine("RESULT");
			foreach (string f in this.Findings()) { sb.AppendLine("- " + f); }
			for (int i = 0; i < Steps.Length; i++)
			{
				sb.AppendLine();
				sb.AppendLine("STEP " + (i + 1) + ": " + Steps[i]);
				if (this.rec[i] == null) { sb.AppendLine("  not recorded"); continue; }
				sb.AppendLine("  You said it ended " + (this.unlocked[i] ? "UNLOCKED." : "LOCKED."));
				LockSample first = this.rec[i][0];
				sb.AppendLine("  Start: C8=" + Hex.ToStr(first.Raw, first.Raw.Length));
				List<string> on = new List<string>();
				foreach (MappedLayout.Item it in first.Layout.Items)
				{
					int? v = first.Get(it.Param.Index);
					if (v.HasValue && v.Value != 0 && !LockSignal.Unnamed(it.Param)) { on.Add(LockSignal.NameOf(it.Param) + ": " + LockSignal.Word(it.Param, v)); }
				}
				sb.AppendLine("  Not zero at the start: " + ((on.Count == 0) ? "nothing" : string.Join(", ", on.ToArray())));
				LockChanges ch = new LockChanges();
				int lines = 0;
				foreach (LockSample x in this.rec[i])
				{
					List<string> c = ch.Add(x);
					if (c.Count == 0) { continue; }
					sb.AppendLine("  " + (x.At - first.At).TotalSeconds.ToString("0.00").PadLeft(6) + " s  " + string.Join(", ", c.ToArray()));
					lines++;
				}
				if (lines == 0) { sb.AppendLine("  nothing changed"); }
			}
			if (bsi != null)
			{
				sb.AppendLine();
				sb.AppendLine("BSI");
				sb.Append(bsi.Describe());
			}
			return sb.ToString();
		}
	}

	internal static class LockCsv
	{
		public static string Build(List<LockSample> list)
		{
			StringBuilder sb = new StringBuilder("time;C8");
			MappedLayout lay = list[0].Layout;
			foreach (MappedLayout.Item it in lay.Items) { sb.Append(";" + LockSignal.NameOf(it.Param).Replace(';', ',')); }
			sb.AppendLine();
			foreach (LockSample s in list)
			{
				sb.Append(s.At.ToString("HH:mm:ss.fff") + ";" + Hex.ToStr(s.Raw, s.Raw.Length));
				foreach (MappedLayout.Item it in lay.Items) { sb.Append(";" + s.Get(it.Param.Index)); }
				sb.AppendLine();
			}
			return sb.ToString();
		}
	}
}
