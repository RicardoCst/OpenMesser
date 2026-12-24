// The "Live values and graphs" window: pick values of any unit, watch them, save them. The reading and drawing
// are in Graphs.cs. It only reads. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace ZoneTool
{
	internal class GraphForm : LiveForm
	{
		private const int MostLanes = 8;

		private class View_ : Control
		{
			public View_() { this.DoubleBuffered = true; this.ResizeRedraw = true; }
		}

		private readonly ITransport tr;
		private readonly DemoCar demo;
		private GraphReader reader;
		private readonly List<GraphSeries> shown = new List<GraphSeries>();
		private readonly GraphPainter painter = new GraphPainter { Back = Theme.Panel, Lane = Theme.Input, Grid = Color.FromArgb(38, 52, 76), Ink = Theme.Text, Sub = Theme.Sub, Line = Theme.Cyan };

		private View_ view;
		private ComboBox window;
		private Button pause;
		private HScrollBar scroll;
		private bool paused;
		private DateTime frozen;
		private DateTime? hover;

		private ComboBox pick;
		private Label who;
		private TextBox filter;
		private CheckBox settings;
		private ListView list;
		private Label count;
		private bool filling;
		private CarUnit unit;
		private readonly Dictionary<string, byte[]> latest = new Dictionary<string, byte[]>();
		private readonly Dictionary<string, MappedLayout> layouts = new Dictionary<string, MappedLayout>();

		private ListView table;

		public GraphForm(ITransport tr, bool isDemo, Action<string> log)
			: base(Txt.F("Live values and graphs: {0}", Cars.Current.Title), new string[] { Txt.T("Graphs"), Txt.T("Choose values"), Txt.T("Table"), Txt.T("How to use this") }, isDemo, log)
		{
			this.demo = isDemo ? new DemoCar(Cars.Current) : null;
			this.tr = isDemo ? this.demo : tr;
			this.painter.Font = this.Font;
			this.painter.Bold = this.Big;
			this.BuildGraphs(this.Pages[0]);
			this.BuildPick(this.Pages[1]);
			this.table = this.NewList(this.Pages[2], 10, 10, 956, 544);
			this.table.Columns.Add(Txt.T("Time"), 110);
			this.table.Columns.Add(Txt.T("Value"), 420);
			this.table.Columns.Add(Txt.T("Reading"), 260);
			this.table.Columns.Add(Txt.T("Raw"), 140);
			this.HelpPage(this.Pages[3], Txt.Lines(HelpText));
			this.ShowPage(1);
		}

		private ListView NewList(Panel p, int x, int y, int w, int h)
		{
			ListView l = new ListView
			{
				Left = x, Top = y, Width = w, Height = h, View = View.Details, FullRowSelect = true, HideSelection = false, BorderStyle = BorderStyle.FixedSingle,
				BackColor = Theme.Input, ForeColor = Theme.Text, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true
			};
			typeof(Control).GetProperty("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(l, true, null);
			p.Controls.Add(l);
			return l;
		}

		// ---------------- pages ----------------

		private void BuildGraphs(Panel p)
		{
			p.Controls.Add(this.Lbl(Txt.T("Show:"), 12, 13, 40, Theme.Sub));
			this.window = new ComboBox { Left = 54, Top = 10, Width = 130, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Input, ForeColor = Theme.Text };
			this.window.Items.AddRange(new object[] { Txt.T("Last 30 seconds"), Txt.T("Last minute"), Txt.T("Last 5 minutes"), Txt.T("Last 15 minutes"), Txt.T("Everything") });
			this.window.SelectedIndex = 1;
			this.window.SelectedIndexChanged += delegate(object s, EventArgs e) { this.view.Invalidate(); };
			p.Controls.Add(this.window);
			this.pause = this.Btn(Txt.T("Hold still"), 196, 8, 110, Theme.Card, Theme.Text);
			this.pause.Click += delegate(object s, EventArgs e) { this.Hold(!this.paused); };
			p.Controls.Add(this.pause);
			Button csv = this.Btn(Txt.T("Save for Excel (CSV)"), 580, 8, 160, Theme.Card, Theme.Text);
			csv.Click += delegate(object s, EventArgs e) { if (this.Any()) { this.SaveText("graphs", "values", ".csv", GraphFile.Csv(this.shown, CultureInfo.CurrentCulture)); } };
			p.Controls.Add(csv);
			Button png = this.Btn(Txt.T("Save picture"), 750, 8, 110, Theme.Card, Theme.Text);
			png.Click += delegate(object s, EventArgs e) { if (this.Any()) { this.SavePicture(); } };
			p.Controls.Add(png);
			Button clear = this.Btn(Txt.T("Clear"), 870, 8, 96, Theme.Card, Theme.Text);
			clear.Click += delegate(object s, EventArgs e) { foreach (GraphSeries g in this.shown) { g.Points.Clear(); } this.Hold(false); this.view.Invalidate(); };
			p.Controls.Add(clear);
			this.view = new View_ { Left = 0, Top = 44, Width = 976, Height = 500, BackColor = Theme.Panel };
			this.view.Paint += delegate(object s, PaintEventArgs e)
			{
				if (this.shown.Count == 0) { TextRenderer.DrawText(e.Graphics, Txt.T("Pick values on the page \"Choose values\" first."), this.Big, new Rectangle(0, 0, this.view.Width, this.view.Height), Theme.Sub, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
				DateTime from, to;
				this.Range(out from, out to);
				this.painter.Draw(e.Graphics, this.view.ClientRectangle, this.shown, from, to, this.hover);
			};
			this.view.MouseMove += delegate(object s, MouseEventArgs e)
			{
				Rectangle plot = GraphPainter.Plot(this.view.ClientRectangle);
				DateTime from, to;
				this.Range(out from, out to);
				this.hover = (e.X < plot.Left || e.X > plot.Right) ? (DateTime?)null : from.AddMilliseconds((to - from).TotalMilliseconds * (e.X - plot.Left) / plot.Width);
				this.view.Invalidate();
			};
			this.view.MouseLeave += delegate(object s, EventArgs e) { this.hover = null; this.view.Invalidate(); };
			p.Controls.Add(this.view);
			this.scroll = new HScrollBar { Left = 132, Top = 545, Width = 828, Height = 16, Minimum = 0, Maximum = 1009, LargeChange = 10, Value = 1000, Enabled = false };
			this.scroll.Scroll += delegate(object s, ScrollEventArgs e) { this.view.Invalidate(); };
			p.Controls.Add(this.scroll);
		}

		private void BuildPick(Panel p)
		{
			this.pick = new ComboBox { Left = 10, Top = 10, Width = 400, DropDownWidth = 560, DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 30, FlatStyle = FlatStyle.Flat, BackColor = Theme.Input, ForeColor = Theme.Text };
			this.pick.Items.Add(Obd.Module);
			foreach (CarModule m in Cars.Current.PickList()) { this.pick.Items.Add(m); }
			this.pick.SelectedIndex = (this.pick.Items.Count > 1) ? 1 : 0;
			this.pick.SelectedIndexChanged += delegate(object s, EventArgs e) { this.Look(); };
			p.Controls.Add(this.pick);
			this.who = this.Lbl("", 422, 13, 544, Theme.Text);
			p.Controls.Add(this.who);
			p.Controls.Add(this.Lbl(Txt.T("Search:"), 12, 46, 52, Theme.Sub));
			this.filter = new TextBox { Left = 66, Top = 42, Width = 240, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Input, ForeColor = Theme.Text };
			this.filter.TextChanged += delegate(object s, EventArgs e) { this.FillList(); };
			p.Controls.Add(this.filter);
			this.settings = new CheckBox { Left = 322, Top = 42, Width = 240, Height = 22, Text = Txt.T("Also settings and identification"), ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
			this.settings.CheckedChanged += delegate(object s, EventArgs e) { this.FillList(); };
			p.Controls.Add(this.settings);
			this.count = this.Lbl("", 580, 46, 260, Theme.Sub);
			p.Controls.Add(this.count);
			Button none = this.Btn(Txt.T("Untick all"), 856, 40, 110, Theme.Card, Theme.Text);
			none.Height = 24;
			none.Click += delegate(object s, EventArgs e) { this.shown.Clear(); this.Plan(); this.FillList(); };
			p.Controls.Add(none);
			this.list = this.NewList(p, 10, 74, 956, 480);
			this.list.CheckBoxes = true;
			this.list.Columns.Add(Txt.F("Tick up to {0} values, also from different units", MostLanes), 560);
			this.list.Columns.Add(Txt.T("Now"), 260);
			this.list.Columns.Add(Txt.T("Record"), 100);
			this.list.ItemChecked += delegate(object s, ItemCheckedEventArgs e) { if (!this.filling) { this.Tick(e.Item); } };
		}

		private bool Any()
		{
			if (this.shown.Exists(delegate(GraphSeries g) { return g.Points.Count > 0; })) { return true; }
			MessageBox.Show(this, Txt.T("Nothing measured yet."), this.Text);
			return false;
		}

		// ---------------- time ----------------

		private void Hold(bool on)
		{
			this.paused = on;
			this.frozen = DateTime.Now;
			this.pause.Text = on ? Txt.T("Follow again") : Txt.T("Hold still");
			this.pause.BackColor = on ? Theme.Amber : Theme.Card;
			this.pause.ForeColor = on ? Color.Black : Theme.Text;
			this.scroll.Enabled = on;
			this.scroll.Value = 1000;
			this.view.Invalidate();
		}

		private DateTime First()
		{
			DateTime t = DateTime.MaxValue;
			foreach (GraphSeries g in this.shown) { if (g.Points.Count > 0 && g.Points[0].At < t) { t = g.Points[0].At; } }
			return (t == DateTime.MaxValue) ? DateTime.Now.AddSeconds(-10) : t;
		}

		private void Range(out DateTime from, out DateTime to)
		{
			DateTime first = this.First();
			to = this.paused ? this.frozen : DateTime.Now;
			double sec = new double[] { 30, 60, 300, 900, Math.Max(10, (to - first).TotalSeconds) }[Math.Max(0, this.window.SelectedIndex)];
			if (this.paused && (to - first).TotalSeconds > sec) { to = first.AddSeconds(sec + ((to - first).TotalSeconds - sec) * this.scroll.Value / 1000.0); }
			from = to.AddSeconds(-sec);
		}

		// ---------------- picking ----------------

		private static string Key(string address, string record) { return address + " " + record; }

		private void Look()
		{
			this.unit = null;
			this.who.Text = Txt.T("Asking\u2026");
			this.FillList();
			if (this.reader != null) { this.reader.Look((CarModule)this.pick.SelectedItem); }
			this.Plan();
		}

		// The records the reader has to go through: the ones on the graphs, or else what the list shows.
		private void Plan()
		{
			if (this.reader == null) { return; }
			List<KeyValuePair<CarModule, string>> p = new List<KeyValuePair<CarModule, string>>();
			foreach (GraphSeries g in this.shown)
			{
				if (!p.Exists(delegate(KeyValuePair<CarModule, string> x) { return x.Key.Address == g.Address && x.Value == g.Record; })) { p.Add(new KeyValuePair<CarModule, string>(g.Asked, g.Record)); }
			}
			this.reader.Watch(p);
		}

		private void Tick(ListViewItem it)
		{
			KeyValuePair<string, CarValue> v = (KeyValuePair<string, CarValue>)it.Tag;
			string address = this.unit.Module.Address;
			GraphSeries g = this.shown.Find(delegate(GraphSeries x) { return x.Address == address && x.Record == v.Key && x.Value == v.Value; });
			if (it.Checked == (g != null)) { return; }
			if (it.Checked && this.shown.Count >= MostLanes)
			{
				this.filling = true;
				it.Checked = false;
				this.filling = false;
				MessageBox.Show(this, Txt.F("That is {0} values already. More graphs than that get too small to read. Untick one first.", MostLanes), this.Text);
				return;
			}
			if (it.Checked) { this.shown.Add(new GraphSeries { Asked = (CarModule)this.pick.SelectedItem, Address = address, Record = v.Key, Value = v.Value, Who = (this.unit.Module.Kind.Length > 0) ? this.unit.Module.Kind : this.unit.Module.Name }); }
			else { this.shown.Remove(g); }
			this.ShowCount();
			this.Plan();
		}

		private void ShowCount() { this.count.Text = Txt.F("{0} values, {1} ticked", this.list.Items.Count, this.shown.Count); }

		private void FillList()
		{
			this.filling = true;
			this.list.BeginUpdate();
			this.list.Items.Clear();
			if (this.unit != null)
			{
				string[] words = this.filter.Text.ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
				List<ListViewItem> items = new List<ListViewItem>();
				foreach (string rec in this.unit.Order())
				{
					if (!this.settings.Checked && !this.unit.Module.Moves(rec)) { continue; }
					foreach (CarValue v in this.unit.Layout.Records[rec])
					{
						if (v.Kind == 'a' || v.OnlyWith != null) { continue; }
						string name = v.Name + ((v.Group.Length > 0) ? "   (" + v.Group + ")" : ""), hay = (name + " " + rec + " " + v.Unit).ToLowerInvariant();
						if (Array.Exists(words, delegate(string w) { return hay.IndexOf(w, StringComparison.Ordinal) < 0; })) { continue; }
						items.Add(new ListViewItem(new string[] { name, this.Now(rec, v), rec })
						{
							Tag = new KeyValuePair<string, CarValue>(rec, v),
							Checked = this.shown.Exists(delegate(GraphSeries x) { return x.Address == this.unit.Module.Address && x.Record == rec && x.Value == v; })
						});
					}
				}
				// Values nobody has a name for go to the end.
				List<ListViewItem> unnamed = items.FindAll(NoName);
				items.RemoveAll(NoName);
				items.AddRange(unnamed);
				this.list.Items.AddRange(items.ToArray());
			}
			this.list.EndUpdate();
			this.filling = false;
			this.ShowCount();
		}

		private static bool NoName(ListViewItem i) { return System.Text.RegularExpressions.Regex.IsMatch(i.Text, @"flag \d+( |$)|^(Data|Did) |^CONFIG FLAG"); }

		private string Now(string rec, CarValue v)
		{
			byte[] d;
			MappedLayout lay;
			string k = Key(this.unit.Module.Address, rec);
			if (!this.latest.TryGetValue(k, out d)) { return ""; }
			this.layouts.TryGetValue(k, out lay);
			byte[] c = v.Cut(d, lay);
			return (c == null) ? Txt.T("not sent") : v.Text(c);
		}

		// ---------------- reading ----------------

		protected override ILiveReader NewReader()
		{
			this.reader = new GraphReader(this.tr, Cars.Current);
			this.Look();
			return this.reader;
		}

		protected override string Idle { get { return (this.shown.Count > 0) ? "" : Txt.T("Ready. Tick the values you want to watch."); } }

		protected override int Collect()
		{
			int n = 0;
			this.table.BeginUpdate();
			foreach (GraphEvent e in this.reader.Take())
			{
				if (e.Text.Length > 0)
				{
					this.Log(e.Text);
					if (this.unit == null && e.Asked == this.pick.SelectedItem) { this.who.Text = e.Text; }
				}
				if (e.Record == null)
				{
					if (e.Unit == null || e.Asked != this.pick.SelectedItem) { continue; }
					this.unit = e.Unit;
					this.who.Text = (e.Unit.Module == Obd.Module) ? Txt.F("This engine gives {0} of the standard records.", e.Unit.Layout.Order.Count) : e.Unit.Who() + ((e.Unit.Maybe.Count > 1) ? Txt.T(". Pick the type you have below it in the list.") : "");
					this.FillList();
					continue;
				}
				string k = Key(e.Unit.Module.Address, e.Record);
				if (e.Data != null) { n++; this.latest[k] = e.Data; this.layouts[k] = e.Layout; }
				foreach (GraphSeries g in this.shown)
				{
					if (g.Address != e.Unit.Module.Address || g.Record != e.Record) { continue; }
					string old = (g.Points.Count > 0) ? g.Text(g.Points[g.Points.Count - 1]) : null;
					g.Add(e.At, e.Data, e.Layout);
					GraphPoint p = g.Points[g.Points.Count - 1];
					string now = g.Text(p);
					if (now == old) { continue; }
					this.table.Items.Insert(0, new ListViewItem(new string[] { e.At.ToString("HH:mm:ss.fff"), g.Title, now, (p.Raw == null) ? "" : "0x" + Hex.ToStr(p.Raw, p.Raw.Length) }));
					if (this.table.Items.Count > 1000) { this.table.Items.RemoveAt(this.table.Items.Count - 1); }
				}
			}
			this.table.EndUpdate();
			if (this.Pages[1].Visible && this.unit != null && this.shown.Count > 0)
			{
				foreach (ListViewItem it in this.list.CheckedItems)
				{
					KeyValuePair<string, CarValue> v = (KeyValuePair<string, CarValue>)it.Tag;
					string t = this.Now(v.Key, v.Value);
					if (it.SubItems[1].Text != t) { it.SubItems[1].Text = t; }
				}
			}
			if (!this.paused && this.Pages[0].Visible) { this.view.Invalidate(); }
			return n;
		}

		// ---------------- saving ----------------

		private void SavePicture()
		{
			DateTime from, to;
			this.Range(out from, out to);
			string dir = Path.Combine(Plat.DataDir, "graphs");
			string file = Path.Combine(dir, "graph-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + (this.IsDemo ? "-demo" : "") + ".png");
			try
			{
				Directory.CreateDirectory(dir);
				using (Bitmap b = this.Picture(from, to)) { b.Save(file, ImageFormat.Png); }
				this.Log(Txt.F("Saved {0}", file));
				MessageBox.Show(this, Txt.F("Saved:\n{0}", file), this.Text);
			}
			catch (Exception ex) { MessageBox.Show(this, Txt.F("Could not save: {0}", ex.Message), this.Text); }
		}

		private Bitmap Picture(DateTime from, DateTime to)
		{
			Bitmap b = new Bitmap(1280, 60 + Math.Max(2, this.shown.Count) * 130);
			using (Graphics g = Graphics.FromImage(b))
			using (SolidBrush back = new SolidBrush(Theme.Panel), ink = new SolidBrush(Theme.Text), sub = new SolidBrush(Theme.Sub))
			{
				g.FillRectangle(back, 0, 0, b.Width, b.Height);
				g.DrawString(Cars.Current.Title, this.Big, ink, 8, 8);
				string when = Txt.F("{0} to {1}{2}, {3}", from.ToString("yyyy-MM-dd HH:mm:ss"), to.ToString("HH:mm:ss"), this.IsDemo ? Txt.T(", DEMO, invented values") : "", AppInfo.Name);
				g.DrawString(when, this.Font, sub, b.Width - 16 - g.MeasureString(when, this.Font).Width, 10);
				this.painter.Draw(g, new Rectangle(0, 34, b.Width, b.Height - 34), this.shown, from, to, null);
			}
			return b;
		}

		// ---------------- for the tests and screenshots ----------------

		internal bool TickByName(string part, int page)
		{
			foreach (ListViewItem it in this.list.Items)
			{
				if (it.Checked || it.Text.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0) { continue; }
				it.Checked = true;
				this.ShowPage(page);
				return true;
			}
			return false;
		}

		internal void PickUnit(Predicate<CarModule> which) { foreach (object o in this.pick.Items) { if (which((CarModule)o)) { this.pick.SelectedItem = o; return; } } }

		private const string HelpText =
			"WHAT THIS DOES\n" +
			"Shows values of the car over time: battery voltage, temperatures, door switches, anything a unit sends. It only reads.\n" +
			"\n" +
			"HOW TO USE IT\n" +
			"1. On \"Choose values\" pick a unit at the top. The program finds out which type it is and lists what it can send.\n" +
			"2. Tick up to 8 values. You can pick another unit and tick more: they are read in turn.\n" +
			"3. Go to \"Graphs\". Move the mouse over a graph to see every value at that moment. \"Hold still\" stops the picture (not the reading), and then you can scroll back.\n" +
			"\n" +
			"Every value has its own scale at the left. A value with names, such as open and closed, is drawn as steps between the names. A gap means the unit didn't answer for more than 5 seconds.\n" +
			"\n" +
			"HOW FAST\n" +
			"One reading takes about 0.02 to 0.1 seconds. With 8 values from different units each is read a few times a second, so a very short pulse can be missed. Fewer values are read more often.\n" +
			"\n" +
			"STANDARD OBD VALUES\n" +
			"The first entry of the list works on nearly every petrol car since 2001 and diesel since 2004, whatever the make. These values are on pins 6/14 of the plug, and PSA's own ones on pins 3/8. Connect with the entry of your adapter that ends in 6/14 to see them.\n" +
			"\n" +
			"SAVING\n" +
			"\"Save for Excel\" writes every reading with its time and raw bytes. \"Save picture\" saves what the graph shows. The whole conversation is also kept in the session (Tools > Sessions), so you can replay it and make other graphs of it later.\n" +
			"\n" +
			"BATTERY\n" +
			"With the ignition on and the engine off, reading for a long time drains the battery.";
	}
}
