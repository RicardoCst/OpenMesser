// Live values over time: reads picked values of several units in turn, keeps them, draws them and saves them.
// The window is in UI/GraphForm.cs. No WinForms here. C# 5 / .NET 4. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;

namespace ZoneTool
{
	// Values every petrol car since 2001 and diesel since 2004 gives in the same way, whatever the make
	// (SAE J1979 / ISO 15031-5). They are on OBD pins 6/14, not on PSA's own diagnostic pins 3/8.
	internal static class Obd
	{
		public static readonly CarModule Module = Make();

		private static CarValue Num(string name, int length, double factor, double offset, string unit) { return new CarValue { Name = name, Kind = 'n', Length = length, Factor = factor, Offset = offset, Unit = unit }; }

		private static CarModule Make()
		{
			CarModule m = new CarModule { Id = "OBD", Node = "OBD", Kind = "Standard OBD values", Name = "Standard OBD values (any make, pins 6/14)", Tx = "7E0", Rx = "7E8", SpeaksUds = true };
			m.Open.Add("0100");
			CarLayout l = new CarLayout { Name = "OBD" };
			CarValue lamp = new CarValue { Name = "Engine warning lamp", Kind = 'e', Mask = 0x80 };
			lamp.States.Add(new KeyValuePair<long, string>(0, "Off"));
			lamp.States.Add(new KeyValuePair<long, string>(1, "On"));
			CarValue count = Num("Number of engine fault codes", 1, 1, 0, "");
			count.Mask = 0x7F;
			Add(l, "01", lamp, count);
			Add(l, "04", Num("Engine load", 1, 100 / 255.0, 0, "%"));
			Add(l, "05", Num("Coolant temperature", 1, 1, -40, "\u00b0C"));
			Add(l, "06", Num("Short term fuel trim, bank 1", 1, 100 / 128.0, -100, "%"));
			Add(l, "07", Num("Long term fuel trim, bank 1", 1, 100 / 128.0, -100, "%"));
			Add(l, "0B", Num("Intake manifold pressure", 1, 1, 0, "kPa"));
			Add(l, "0C", Num("Engine speed", 2, 0.25, 0, "rpm"));
			Add(l, "0D", Num("Vehicle speed", 1, 1, 0, "km/h"));
			Add(l, "0E", Num("Ignition advance", 1, 0.5, -64, "\u00b0"));
			Add(l, "0F", Num("Intake air temperature", 1, 1, -40, "\u00b0C"));
			Add(l, "10", Num("Air flow", 2, 0.01, 0, "g/s"));
			Add(l, "11", Num("Throttle position", 1, 100 / 255.0, 0, "%"));
			Add(l, "1F", Num("Time since the engine started", 2, 1, 0, "s"));
			Add(l, "21", Num("Distance with the warning lamp on", 2, 1, 0, "km"));
			Add(l, "23", Num("Fuel rail pressure", 2, 10, 0, "kPa"));
			Add(l, "2F", Num("Fuel level", 1, 100 / 255.0, 0, "%"));
			Add(l, "31", Num("Distance since the codes were cleared", 2, 1, 0, "km"));
			Add(l, "33", Num("Outside air pressure", 1, 1, 0, "kPa"));
			Add(l, "42", Num("Voltage at the engine control unit", 2, 0.001, 0, "V"));
			Add(l, "46", Num("Outside temperature", 1, 1, -40, "\u00b0C"));
			Add(l, "5C", Num("Oil temperature", 1, 1, -40, "\u00b0C"));
			Add(l, "5E", Num("Fuel use", 2, 0.05, 0, "l/h"));
			m.RawLayouts.Add(l);
			return m;
		}

		private static void Add(CarLayout l, string pid, params CarValue[] v)
		{
			l.Order.Add("01:" + pid);
			l.Records["01:" + pid] = new List<CarValue>(v);
		}

		// Which of them this engine gives: 0100, 0120 and 0140 answer with a bit for each of the next 32.
		public static CarUnit Identify(CarTalk talk)
		{
			CarUnit u = new CarUnit { Module = Module, Answered = true, Known = true, Uds = true };
			u.Maybe.Add(Module);
			CarLayout l = new CarLayout { Name = "OBD" };
			for (int from = 0; from <= 0x40; from += 0x20)
			{
				byte[] d = talk.Read("01:" + from.ToString("X2"), 1500);
				if (d == null || d.Length < 4) { break; }
				for (int i = 0; i < 32; i++)
				{
					string rec = "01:" + (from + 1 + i).ToString("X2");
					if ((d[i / 8] & (0x80 >> (i % 8))) != 0 && Module.Default.Records.ContainsKey(rec)) { l.Order.Add(rec); l.Records[rec] = Module.Default.Records[rec]; }
				}
				if ((d[3] & 1) == 0) { break; }
			}
			u.Layout = l;
			return u;
		}

		// What the invented car answers.
		public static string Demo(string cmd, double wave)
		{
			string rec = Records.Of(cmd);
			if (rec == null || !rec.StartsWith("01:")) { return ""; }
			int pid = Convert.ToInt32(rec.Substring(3), 16);
			if (pid == 0 || pid == 0x20 || pid == 0x40)
			{
				uint bits = 0;
				foreach (string r in Module.Default.Order) { int p = Convert.ToInt32(r.Substring(3), 16); if (p > pid && p <= pid + 32) { bits |= 0x80000000u >> (p - pid - 1); } }
				if (pid < 0x40) { bits |= 1; }
				return Records.Ok(rec) + bits.ToString("X8");
			}
			List<CarValue> v;
			if (!Module.Default.Records.TryGetValue(rec, out v)) { return "7F0112"; }
			double x;
			switch (pid)
			{
				case 0x01: return Records.Ok(rec) + "81076500";
				case 0x0C: x = 870 + 60 * wave; break;
				case 0x05: case 0x5C: x = 88 + 3 * wave; break;
				case 0x42: x = 13.9 + 0.3 * wave; break;
				case 0x0D: x = 0; break;
				case 0x46: case 0x0F: x = 16 + wave; break;
				default: x = v[0].Offset + v[0].Factor * (60 + 25 * wave); break;
			}
			return Records.Ok(rec) + ((long)Math.Round((x - v[0].Offset) / v[0].Factor)).ToString((v[0].Length == 2) ? "X4" : "X2");
		}
	}

	// ---------------- reading ----------------

	internal class GraphEvent
	{
		public DateTime At = DateTime.Now;
		public CarModule Asked;
		public CarUnit Unit;             // set when a unit was identified
		public string Record;            // set when a record was read
		public byte[] Data;              // null = no answer this time
		public MappedLayout Layout;
		public string Text = "";
	}

	// Reads the picked records of any number of units, one after the other, until stopped.
	internal class GraphReader : LiveReader<GraphEvent>
	{
		private class At_
		{
			public CarModule Asked;
			public CarUnit Unit;
			public CarLink Link;
			public int Misses;
			public readonly HashSet<string> Told = new HashSet<string>();   // refused records that were reported
			public DateTime Later;           // lost: don't try before this time
		}

		private readonly CarPack pack;
		private readonly CarTalk talk;
		private readonly Dictionary<string, At_> units = new Dictionary<string, At_>();
		private CarModule look;
		private List<KeyValuePair<CarModule, string>> plan = new List<KeyValuePair<CarModule, string>>();
		public int LostMs = 4000;

		public GraphReader(ITransport tr, CarPack pack) : base(tr, "", "", "")
		{
			this.pack = pack;
			this.PauseMs = 5;
			this.talk = new CarTalk(tr) { Stopping = delegate() { return this.Stopping; } };
		}

		// Find out what sits at the address of this unit.
		public void Look(CarModule m) { lock (this.Gate) { this.look = m; } }

		// The records to read from now on.
		public void Watch(List<KeyValuePair<CarModule, string>> records) { lock (this.Gate) { this.plan = new List<KeyValuePair<CarModule, string>>(records); } }

		private At_ Get(CarModule m)
		{
			At_ a;
			if (!this.units.TryGetValue(m.Address, out a)) { this.units[m.Address] = a = new At_ { Asked = m }; }
			return a;
		}

		private bool Ready(At_ a)
		{
			if (a.Link != null) { this.talk.Select(a.Asked); return true; }
			if (DateTime.Now < a.Later) { return false; }
			a.Link = this.talk.Open(a.Asked);
			if (a.Link == null)
			{
				a.Later = DateTime.Now.AddMilliseconds(this.LostMs);
				this.Add(new GraphEvent { Asked = a.Asked, Text = Txt.F("{0} doesn't answer.{1}", a.Asked.Name, (a.Asked == Obd.Module) ? Txt.T(" These values are on pins 6/14: connect with the 6/14 entry of your adapter.") : Txt.T(" Is the ignition on?")) });
				return false;
			}
			a.Misses = 0;
			if (a.Unit == null) { a.Unit = (a.Asked == Obd.Module) ? Obd.Identify(this.talk) : this.talk.Identify(a.Asked, a.Link.Uds, this.pack); }
			return true;
		}

		protected override string Work()
		{
			try
			{
				while (!this.Stopping)
				{
					CarModule l;
					List<KeyValuePair<CarModule, string>> p;
					lock (this.Gate) { l = this.look; this.look = null; p = this.plan; }
					if (l != null)
					{
						At_ a = this.Get(l);
						a.Later = DateTime.MinValue;
						// Another type at the same address was asked for by name.
						if (a.Asked != l && a.Unit != null && a.Unit.Module != l && !l.Other && !a.Unit.Known) { a.Unit = null; if (a.Link != null) { this.talk.Close(a.Link); a.Link = null; } a.Asked = l; }
						if (this.Ready(a)) { this.Add(new GraphEvent { Asked = l, Unit = a.Unit }); }
					}
					bool any = false;
					foreach (KeyValuePair<CarModule, string> r in p)
					{
						if (this.Stopping) { break; }
						lock (this.Gate) { if (this.look != null || this.plan != p) { break; } }
						At_ a = this.Get(r.Key);
						if (!this.Ready(a) || !a.Unit.Layout.Records.ContainsKey(r.Value)) { continue; }
						any = true;
						MappedLayout lay = this.talk.LayoutOf(a.Unit, r.Value);
						DateTime at = DateTime.Now;
						byte[] d = this.talk.Read(r.Value, 500);
						if (d == null && a.Unit.Module.Moves(r.Value) && this.talk.Deeper(a.Link, a.Unit.Module)) { d = this.talk.Read(r.Value, 500); }
						bool refused = d == null && this.talk.Refusal.Length > 0;
						if (refused && a.Told.Add(r.Value)) { this.Add(new GraphEvent { Asked = r.Key, Text = Txt.F("{0} refuses record {1} ({2}).", a.Unit.Module.Name, r.Value, this.talk.Refusal) }); }
						this.Add(new GraphEvent { At = at, Asked = r.Key, Unit = a.Unit, Record = r.Value, Data = d, Layout = lay });
						if (d != null || refused) { a.Misses = 0; }
						// It may have dropped the session: open it again the next time.
						else if (++a.Misses >= 3) { a.Link = null; }
						this.Pause(this.PauseMs);
					}
					if (!any) { this.Pause(30); }
				}
				return "";
			}
			finally
			{
				foreach (At_ a in this.units.Values)
				{
					if (a.Link == null) { continue; }
					this.talk.Select(a.Asked);
					this.talk.Close(a.Link);
				}
			}
		}
	}

	// ---------------- keeping ----------------

	internal struct GraphPoint
	{
		public DateTime At;
		public double Y;                 // NaN = the car gave no value
		public byte[] Raw;
	}

	// One value over time.
	internal class GraphSeries
	{
		public const int Most = 100000;

		public CarModule Asked;
		public string Address = "", Record = "", Who = "";
		public CarValue Value;
		public readonly List<GraphPoint> Points = new List<GraphPoint>();

		public string Title { get { return this.Value.Name + "  (" + this.Who + ")"; } }

		public void Add(DateTime at, byte[] data, MappedLayout lay)
		{
			byte[] cut = (data == null) ? null : this.Value.Cut(data, lay);
			double? y = this.Value.Point(cut);
			if (this.Points.Count >= Most) { this.Points.RemoveRange(0, Most / 10); }
			this.Points.Add(new GraphPoint { At = at, Y = y ?? double.NaN, Raw = cut });
		}

		public string Text(GraphPoint p) { return (p.Raw == null) ? Txt.T("no answer") : this.Value.Text(p.Raw); }

		// The last point at or before this time; -1 = none.
		public int Before(DateTime t)
		{
			int lo = 0, hi = this.Points.Count - 1, r = -1;
			while (lo <= hi)
			{
				int m = (lo + hi) / 2;
				if (this.Points[m].At <= t) { r = m; lo = m + 1; } else { hi = m - 1; }
			}
			return r;
		}
	}

	internal static class GraphFile
	{
		private static string Quote(string s, string sep) { return (s.Contains(sep) || s.Contains("\"") || s.Contains("\n")) ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }

		// One line for each reading, with the raw bytes beside the value. c decides about decimal comma and
		// separator, so that the spreadsheet on the same PC opens it right.
		public static string Csv(List<GraphSeries> all, CultureInfo c)
		{
			string sep = (c.NumberFormat.NumberDecimalSeparator == ",") ? ";" : ",";
			StringBuilder sb = new StringBuilder(Txt.T("Time"));
			foreach (GraphSeries s in all)
			{
				string unit = (s.Value.IsNumber && s.Value.Unit.Length > 0) ? " [" + s.Value.Unit + "]" : "";
				sb.Append(sep).Append(Quote(s.Title + unit, sep)).Append(sep).Append(Quote(Txt.F("{0} raw, record {1}", s.Value.Name, s.Record), sep));
			}
			sb.Append("\r\n");
			int[] at = new int[all.Count];
			for (;;)
			{
				DateTime t = DateTime.MaxValue;
				for (int i = 0; i < all.Count; i++) { if (at[i] < all[i].Points.Count && all[i].Points[at[i]].At < t) { t = all[i].Points[at[i]].At; } }
				if (t == DateTime.MaxValue) { break; }
				sb.Append(t.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
				for (int i = 0; i < all.Count; i++)
				{
					sb.Append(sep);
					string raw = "";
					if (at[i] < all[i].Points.Count && all[i].Points[at[i]].At == t)
					{
						GraphPoint p = all[i].Points[at[i]++];
						if (p.Raw != null) { raw = "0x" + Hex.ToStr(p.Raw, p.Raw.Length); }
						if (all[i].Value.IsNumber && !double.IsNaN(p.Y)) { sb.Append(p.Y.ToString("0.####", c)); }
						else if (p.Raw != null) { sb.Append(Quote(all[i].Text(p), sep)); }
					}
					sb.Append(sep).Append(raw);
				}
				sb.Append("\r\n");
			}
			return sb.ToString();
		}
	}

	// ---------------- drawing ----------------

	// One lane for each value above a shared time axis. Every lane has its own scale, so values with
	// different units never share one.
	internal class GraphPainter
	{
		private const int Left = 132, Right = 16, Axis = 24, Head = 22;

		public Color Back, Lane, Grid, Ink, Sub, Line;
		public Font Font, Bold;

		public static Rectangle Plot(Rectangle area) { return Rectangle.FromLTRB(area.Left + Left, area.Top, area.Right - Right, area.Bottom - Axis); }

		private static double Nice(double step)
		{
			double p = Math.Pow(10, Math.Floor(Math.Log10(step))), f = step / p;
			return ((f <= 1) ? 1 : (f <= 2) ? 2 : (f <= 5) ? 5 : 10) * p;
		}

		private static string Tick(double y, double step) { return y.ToString("F" + Math.Max(0, Math.Min(4, (int)Math.Ceiling(-Math.Log10(step) - 1e-9))), CultureInfo.InvariantCulture); }

		// hover: the time under the mouse, or null.
		public void Draw(Graphics g, Rectangle area, List<GraphSeries> all, DateTime from, DateTime to, DateTime? hover)
		{
			g.SmoothingMode = SmoothingMode.AntiAlias;
			using (SolidBrush b = new SolidBrush(this.Back)) { g.FillRectangle(b, area); }
			Rectangle plot = Plot(area);
			if (all.Count == 0 || plot.Width < 40 || plot.Height < 40) { return; }
			double span = Math.Max(1, (to - from).TotalMilliseconds);
			Func<DateTime, float> x = delegate(DateTime t) { return plot.Left + (float)((t - from).TotalMilliseconds / span * plot.Width); };
			using (Pen grid = new Pen(this.Grid))
			using (SolidBrush ink = new SolidBrush(this.Ink), sub = new SolidBrush(this.Sub), lane = new SolidBrush(this.Lane))
			using (StringFormat right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
			using (StringFormat one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
			{
				float each = plot.Height / (float)all.Count;
				// time axis: round steps
				double step = 1000;
				foreach (double s in new double[] { 1000, 2000, 5000, 10000, 15000, 30000, 60000, 120000, 300000, 600000, 1800000, 3600000 }) { step = s; if (span / s <= Math.Max(2, plot.Width / 90)) { break; } }
				List<DateTime> ticks = new List<DateTime>();
				DateTime t0 = from.Date.AddMilliseconds(Math.Ceiling((from - from.Date).TotalMilliseconds / step) * step);
				for (DateTime t = t0; t <= to; t = t.AddMilliseconds(step)) { ticks.Add(t); }
				for (int i = 0; i < all.Count; i++)
				{
					RectangleF r = new RectangleF(plot.Left, plot.Top + i * each + Head, plot.Width, each - Head - 6);
					if (r.Height < 8) { continue; }
					g.FillRectangle(lane, r);
					foreach (DateTime t in ticks) { g.DrawLine(grid, x(t), r.Top, x(t), r.Bottom); }
					GraphSeries s = all[i];
					int cur = s.Before(hover ?? to);
					string now = (cur < 0) ? "" : s.Text(s.Points[cur]);
					float w = g.MeasureString(now, this.Bold).Width + 8;
					g.DrawString(s.Title, this.Font, sub, new RectangleF(area.Left + 6, r.Top - Head + 2, Math.Max(40, area.Width - w - 30), Head), one);
					g.DrawString(now, this.Bold, ink, plot.Right - w, r.Top - Head + 1);
					this.DrawLane(g, r, s, from, to, x, grid, sub, right, area.Left);
					if (hover != null && cur >= 0 && !double.IsNaN(s.Points[cur].Y)) { using (Pen h = new Pen(this.Ink)) { h.DashStyle = DashStyle.Dot; g.DrawLine(h, x(hover.Value), r.Top, x(hover.Value), r.Bottom); } }
				}
				float last = float.MinValue;
				foreach (DateTime t in ticks)
				{
					string s = t.ToString((step < 60000) ? "HH:mm:ss" : "HH:mm");
					float w = g.MeasureString(s, this.Font).Width, at = Math.Min(x(t) - w / 2, area.Right - w);
					if (at < last + 8) { continue; }
					g.DrawString(s, this.Font, sub, at, plot.Bottom + 3);
					last = at + w;
				}
			}
		}

		private void DrawLane(Graphics g, RectangleF r, GraphSeries s, DateTime from, DateTime to, Func<DateTime, float> x, Pen grid, Brush sub, StringFormat right, int textLeft)
		{
			int a = Math.Max(0, s.Before(from)), b = s.Before(to);
			double lo = double.MaxValue, hi = double.MinValue;
			List<double> levels = new List<double>();
			for (int i = a; i <= b; i++)
			{
				double y = s.Points[i].Y;
				if (double.IsNaN(y)) { continue; }
				lo = Math.Min(lo, y);
				hi = Math.Max(hi, y);
				if (!s.Value.IsNumber && !levels.Contains(y) && levels.Count < 12) { levels.Add(y); }
			}
			if (lo > hi) { g.DrawString((b < a || s.Points.Count == 0) ? Txt.T("waiting for the car") : Txt.T("no value in this time"), this.Font, sub, r.Left + 8, r.Top + r.Height / 2 - 8); return; }
			RectangleF label = new RectangleF(textLeft + 2, 0, r.Left - textLeft - 8, 16);
			Func<double, float> yy;
			if (s.Value.IsNumber)
			{
				double step = Nice(Math.Max((hi - lo) / Math.Max(1, Math.Min(4, r.Height / 26)), Math.Max(Math.Abs(s.Value.Factor), Math.Abs(hi) / 500)));
				lo = Math.Floor(lo / step + 1e-9) * step;
				hi = Math.Ceiling(hi / step - 1e-9) * step;
				if (hi - lo < step / 2) { lo -= step; hi += step; }
				double l = lo, h = hi;
				yy = delegate(double v) { return r.Bottom - 5 - (float)((v - l) / (h - l) * (r.Height - 10)); };
				int n = (int)Math.Round((hi - lo) / step), skip = Math.Max(1, (int)Math.Ceiling(n * 15 / Math.Max(15, r.Height - 10)));
				for (int i = 0; i <= n; i += skip)
				{
					float at = yy(lo + i * step);
					g.DrawLine(grid, r.Left, at, r.Right, at);
					label.Y = at - 8;
					g.DrawString(Tick(lo + i * step, step), this.Font, sub, label, right);
				}
			}
			else
			{
				// States are names, not amounts: evenly spaced, whatever their number is.
				levels.Sort();
				yy = delegate(double v)
				{
					int i = levels.IndexOf(v);
					if (i < 0) { i = levels.Count - 1; }
					return (levels.Count == 1) ? r.Top + r.Height / 2 : r.Bottom - 9 - i * (r.Height - 18) / (levels.Count - 1);
				};
				float lastY = float.MaxValue;
				foreach (double v in levels)
				{
					float at = yy(v);
					g.DrawLine(grid, r.Left, at, r.Right, at);
					if (lastY - at < 14) { continue; }
					lastY = at;
					label.Y = at - 8;
					for (int i = b; i >= a; i--) { if (s.Points[i].Y == v) { g.DrawString(s.Text(s.Points[i]), this.Font, sub, label, right); break; } }
				}
			}
			Region old = g.Clip;
			g.SetClip(r, CombineMode.Intersect);
			using (Pen line = new Pen(this.Line, 2f) { LineJoin = LineJoin.Round })
			using (SolidBrush dot = new SolidBrush(this.Line))
			{
				List<PointF> run = new List<PointF>();
				float px = float.MinValue, minY = 0, maxY = 0;
				DateTime prev = DateTime.MinValue;
				for (int i = a; i <= b; i++)
				{
					GraphPoint p = s.Points[i];
					// Nothing heard for a while: leave a gap instead of drawing a line nobody measured.
					if (double.IsNaN(p.Y) || (prev != DateTime.MinValue && (p.At - prev).TotalSeconds > 5)) { this.Flush(g, line, dot, run); px = float.MinValue; }
					prev = p.At;
					if (double.IsNaN(p.Y)) { continue; }
					float X = x(p.At), Y = yy(p.Y);
					if (!s.Value.IsNumber && run.Count > 0) { run.Add(new PointF(X, run[run.Count - 1].Y)); }
					// Many readings on one pixel: keep the highest and lowest, so peaks stay visible.
					if (s.Value.IsNumber && X - px < 1 && run.Count > 0)
					{
						if (Y < minY) { minY = Y; run.Add(new PointF(X, Y)); }
						else if (Y > maxY) { maxY = Y; run.Add(new PointF(X, Y)); }
						continue;
					}
					run.Add(new PointF(X, Y));
					px = X;
					minY = maxY = Y;
				}
				this.Flush(g, line, dot, run);
			}
			g.Clip = old;
			old.Dispose();
		}

		private void Flush(Graphics g, Pen line, Brush dot, List<PointF> run)
		{
			if (run.Count == 1) { g.FillEllipse(dot, run[0].X - 3, run[0].Y - 3, 6, 6); }
			else if (run.Count > 1) { g.DrawLines(line, run.ToArray()); }
			run.Clear();
		}
	}
}
