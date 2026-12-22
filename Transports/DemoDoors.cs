// Two invented sliding doors, so the door window can be tried without a car. GPL-3.0.
// The sequence follows a published description of PSA's sliding doors (release, clutch and motor,
// 156 sensor pulses). The values prove nothing about a real module.
using System;
using System.Diagnostics;

namespace ZoneTool
{
	internal class DemoDoors : ITransport
	{
		private const int ReleaseMs = 300, MoveMs = 3500, Pulses = 156;

		private readonly Func<long> now;
		private readonly bool[] open = new bool[2];
		private readonly long[] start = new long[] { -100000, -100000 };

		public DemoDoors() : this(null) { }

		public DemoDoors(Func<long> clock)
		{
			Stopwatch sw = Stopwatch.StartNew();
			this.now = clock ?? delegate() { return sw.ElapsedMilliseconds; };
		}

		public Action<string> Log { set { } }

		public bool IsOpen { get { return true; } }

		public string Open(string p) { return ""; }

		public void Close() { }

		public void SelectEcu(string tx, string rx) { }

		public bool Moving(int side) { return this.now() - this.start[side] < ReleaseMs + MoveMs; }

		// Starts opening a shut door or shutting an open one; ignored while it moves.
		public void Toggle(int side)
		{
			if (this.Moving(side)) { return; }
			this.open[side] = !this.open[side];
			this.start[side] = this.now();
		}

		// 0 = shut .. 156 = fully open
		private double Position(int side)
		{
			double t = Math.Min(1.0, Math.Max(0.0, (this.now() - this.start[side] - ReleaseMs) / (double)MoveMs));
			return Pulses * (this.open[side] ? t : 1.0 - t);
		}

		public string Send(string cmd, string[] tokens, int maxMs)
		{
			return Recorder.Pass("755", "655", cmd, delegate() { return this.SendNow(cmd, tokens, maxMs); });
		}

		private string SendNow(string cmd, string[] tokens, int maxMs)
		{
			switch ((cmd ?? "").ToUpperInvariant())
			{
				case "10C0": return "50C0";
				case "1081": return "5081";
				case "3E": return "7E";
				case "2180": return "6180" + new string('0', 44);
				case "21C0": return "61C0" + this.Outputs();
				case "21C2": return "61C2" + this.Sensors();
				default: return "7F" + (cmd ?? "").PadRight(2, '0').Substring(0, 2) + "12";
			}
		}

		private string Outputs()
		{
			byte[] b = new byte[4];
			for (int i = 0; i < 2; i++)
			{
				bool moving = this.Moving(i), releasing = moving && this.now() - this.start[i] < ReleaseMs;
				double p = this.Position(i);
				// The door contact goes on as soon as the lock is released, and off again once the door is home.
				if (p >= 1 || this.open[i]) { b[i] |= 0x20; }
				if (p >= Pulses) { b[i] |= 0x10; }
				if (moving && !releasing) { b[i + 2] |= 0x80; }
				if (releasing && this.open[i]) { b[i + 2] |= 0x20; }
				if (moving || this.open[i]) { b[i + 2] |= 0x10; }
			}
			return Hex.ToStr(b, 4);
		}

		private string Sensors()
		{
			byte[] b = new byte[2];
			for (int i = 0; i < 2; i++)
			{
				if (!this.Moving(i)) { continue; }
				double p = this.Position(i);
				if (p - Math.Floor(p) < 0.5) { b[i] |= 0x08; }
				p += 0.25;
				if (p - Math.Floor(p) < 0.5) { b[i] |= 0x04; }
			}
			return Hex.ToStr(b, 2);
		}
	}
}
