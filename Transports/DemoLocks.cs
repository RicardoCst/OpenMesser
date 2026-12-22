// An invented BSI and two locks, so the locking window can be tried without a car. GPL-3.0.
// It plays one possible fault: the right lock sticks, so the BSI locks the car again; every fifth
// remote unlock works. Timing and values are made up and prove nothing about a real BSI.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace ZoneTool
{
	internal class DemoLocks : ITransport
	{
		// Which values this invented BSI says it has, in packing order.
		private static readonly int[] C8 = new int[] { 3, 4, 5, 6, 7, 9, 10, 11, 12, 18, 19, 22, 23, 31, 32, 38, 45, 46, 58, 59, 60, 61, 62, 63, 64, 65, 68, 69, 80, 82, 83 };
		private static readonly int[] C7 = new int[] { 4, 6, 8, 16, 20, 32, 35 };
		private static readonly int[] B2 = new int[] { 41, 62, 107, 165, 175, 176 };

		private class Change { public long At; public int Index; public int Value; }

		private readonly Func<long> now;
		private readonly Dictionary<int, int> v = new Dictionary<int, int>();
		private readonly List<Change> due = new List<Change>();
		private int unlocks;

		public DemoLocks() : this(null) { }

		public DemoLocks(Func<long> clock)
		{
			Stopwatch sw = Stopwatch.StartNew();
			this.now = clock ?? delegate() { return sw.ElapsedMilliseconds; };
			this.v[LockSignal.Status] = 1;
			this.v[LockSignal.LeftInfo2] = this.v[LockSignal.RightInfo2] = 1;
		}

		public Action<string> Log { set { } }

		public bool IsOpen { get { return true; } }

		public string Open(string p) { return ""; }

		public void Close() { }

		public void SelectEcu(string tx, string rx) { }

		private void In(int ms, int index, int value) { this.due.Add(new Change { At = this.now() + ms, Index = index, Value = value }); }

		private void Pulse(int from, int ms, int index) { this.In(from, index, 1); this.In(from + ms, index, 0); }

		// A lock shows "info 2" while unlocked and "info 3" while locked.
		private void Left(int ms, bool open) { this.In(ms, LockSignal.LeftInfo2, open ? 1 : 0); this.In(ms, LockSignal.LeftInfo3, open ? 0 : 1); }

		private void Right(int ms, bool open) { this.In(ms, LockSignal.RightInfo2, open ? 1 : 0); this.In(ms, LockSignal.RightInfo3, open ? 0 : 1); }

		// 0 = lock by remote, 1 = unlock by remote, 2 = unlock with the key in the left door
		public void Press(int what)
		{
			this.Apply();
			if (this.due.Count > 0) { return; }
			if (what == 0)
			{
				this.Pulse(0, 200, LockSignal.RemoteKnown);
				this.Pulse(0, 200, 60);
				this.LockAt(100);
				return;
			}
			if (what == 1)
			{
				this.Pulse(0, 200, LockSignal.RemoteKnown);
				this.Pulse(0, 200, 61);
				this.Pulse(100, 300, LockSignal.UnlockOrder);
				this.Left(300, true);
				if (++this.unlocks % 5 == 0) { this.Right(320, true); this.In(500, LockSignal.Status, 1); }
				else { this.LockAt(1000); }
				return;
			}
			this.Pulse(0, 2000, 23);
			this.Left(400, true);
			this.Pulse(1500, 300, LockSignal.UnlockOrder);
			this.Right(1700, true);
			this.In(1900, LockSignal.Status, 1);
		}

		private void LockAt(int ms)
		{
			this.Pulse(ms, 300, LockSignal.LockOrder);
			this.In(ms + 50, LockSignal.Reason, 1);
			this.Left(ms + 200, false);
			this.Right(ms + 220, false);
			this.In(ms + 400, LockSignal.Status, 2);
		}

		private void Apply()
		{
			long t = this.now();
			foreach (Change c in this.due) { if (c.At <= t) { this.v[c.Index] = c.Value; } }
			this.due.RemoveAll(delegate(Change c) { return c.At <= t; });
		}

		public string Send(string cmd, string[] tokens, int maxMs)
		{
			return Recorder.Pass("752", "652", cmd, delegate() { return this.SendNow(cmd, tokens, maxMs); });
		}

		private string SendNow(string cmd, string[] tokens, int maxMs)
		{
			switch ((cmd ?? "").ToUpperInvariant())
			{
				case "10C0": return "50C0";
				case "1081": return "5081";
				case "3E": return "7E";
				case "2180": return "6180" + new string('0', 44);
				case "21C8": this.Apply(); return "61C8" + Pack("C8", C8, this.v);
				case "21C7": return "61C7" + Pack("C7", C7, new Dictionary<int, int> { { 4, 1 }, { 6, 1 }, { 16, 2 }, { 32, 1 } });
				case "21B2": return "61B2" + Pack("B2", B2, new Dictionary<int, int> { { 41, 1 }, { 62, 1 }, { 107, 1 } });
				default:
					if ((cmd ?? "").ToUpperInvariant().StartsWith("35C0")) { return MappedLayout.Answer(cmd, Table(7, C7) + Table(8, C8)); }
					if ((cmd ?? "").ToUpperInvariant().StartsWith("35B0")) { return MappedLayout.Answer(cmd, Table(2, B2)); }
					return "7F" + (cmd ?? "").PadRight(2, '0').Substring(0, 2) + "12";
			}
		}

		private static string Table(int nibble, int[] list)
		{
			StringBuilder sb = new StringBuilder(nibble.ToString("X2"));
			foreach (int i in list) { sb.Append(i.ToString("X2")); }
			return sb.Append("FF").ToString();
		}

		private static string Pack(string record, int[] list, Dictionary<int, int> values)
		{
			MappedLayout lay = MappedLayout.Build(Data.MappedParams[record], new List<int>(list));
			byte[] d = new byte[lay.ByteCount];
			foreach (MappedLayout.Item it in lay.Items)
			{
				int x;
				if (values.TryGetValue(it.Param.Index, out x)) { d[it.Byte] |= (byte)((x << it.Shift) & it.Mask); }
			}
			return Hex.ToStr(d, d.Length);
		}
	}
}
