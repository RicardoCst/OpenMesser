// The "codes and values" window: every unit in the car's pack with readable values and fault codes, and the full
// scan. It only reads. The texts are in CarPack.cs, the reading in CarReader.cs, the report in CarReport.cs. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace ZoneTool
{
	internal class CodesForm : LiveForm
	{
		// One line of the list.
		private class Row
		{
			public string Record;
			public CarValue Value;       // null = the whole record in hex
			public byte[] Cut;
			public string Now = "";
			public string Changed = "";
			public ListViewItem Item;
		}

		private readonly ITransport tr;
		private CarReader reader;

		private ComboBox pick;
		private Label who;
		private TextBox faults;
		private TextBox filter;
		private CheckBox onlyChanged;
		private ListView list;
		private Label count;
		private CarUnit unit;
		private string message = "";
		private bool resting = true;
		private readonly List<Row> rows = new List<Row>();
		private readonly Dictionary<string, List<Row>> byRecord = new Dictionary<string, List<Row>>();
		private readonly List<string> changes = new List<string>();

		private TextBox carReport;
		private CheckBox withValues;
		private CheckBox search;
		private Button scan;
		private Button saveCar;
		private bool scanning;
		private List<CarUnit> units = new List<CarUnit>();

		private TextBox lookFor;
		private TextBox found;

		private readonly CarPack pack = Cars.Current;
		private readonly CarIdentity identity;
		private bool scanFirst;

		public CodesForm(ITransport tr, bool isDemo, CarModule firstModule, bool scanFirst, CarIdentity identity, Action<string> log)
			: base(Txt.F("Codes and values: {0}", Cars.Current.Title), new string[] { Txt.T("One module"), Txt.T("Full scan"), Txt.T("Look up a code"), Txt.T("How to read this") }, isDemo, log)
		{
			this.identity = (identity != null && identity.Best != null && identity.Guesses.Exists(delegate(CarGuess g) { return g.Pack == Cars.Current; })) ? identity : null;
			this.scanFirst = scanFirst;
			this.tr = isDemo ? new DemoCar(Cars.Current) : tr;
			this.BuildModule(this.Pages[0]);
			this.BuildCar(this.Pages[1]);
			this.BuildLookUp(this.Pages[2]);
			this.HelpPage(this.Pages[3], CodesHelp.For(this.pack));
			this.pick.SelectedItem = firstModule;
			if (this.pick.SelectedIndex < 0) { this.pick.SelectedIndex = 0; }
			if (scanFirst) { this.ShowPage(1); }
			this.pick.SelectedIndexChanged += delegate(object s, EventArgs e) { this.AskModule(); };
		}

		// ---------------- pages ----------------

		private void BuildModule(Panel p)
		{
			this.pick = new ComboBox { Left = 10, Top = 10, Width = 330, DropDownWidth = 560, DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 30, FlatStyle = FlatStyle.Flat, BackColor = Theme.Input, ForeColor = Theme.Text };
			foreach (CarModule m in this.pack.PickList()) { this.pick.Items.Add(m); }
			p.Controls.Add(this.pick);
			this.who = this.Lbl("", 352, 13, 614, Theme.Text);
			p.Controls.Add(this.who);
			this.Head(p, Txt.T("Fault codes"), 12, 40, 200);
			this.faults = this.Box(p, 10, 60, 956, 92);
			this.Head(p, Txt.T("Values"), 12, 162, 60);
			p.Controls.Add(this.Lbl(Txt.T("Search:"), 90, 162, 52, Theme.Sub));
			this.filter = new TextBox { Left = 144, Top = 158, Width = 220, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Input, ForeColor = Theme.Text };
			this.filter.TextChanged += delegate(object s, EventArgs e) { this.FillList(); };
			p.Controls.Add(this.filter);
			this.onlyChanged = new CheckBox { Left = 380, Top = 158, Width = 200, Height = 22, Text = Txt.T("Only values that changed"), ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
			this.onlyChanged.CheckedChanged += delegate(object s, EventArgs e) { this.FillList(); };
			p.Controls.Add(this.onlyChanged);
			this.count = this.Lbl("", 590, 162, 230, Theme.Sub);
			p.Controls.Add(this.count);
			Button save = this.Btn(Txt.T("Save as text"), 836, 156, 130, Theme.Card, Theme.Text);
			save.Height = 24;
			save.Click += delegate(object s, EventArgs e) { this.SaveModule(); };
			p.Controls.Add(save);
			this.list = new ListView
			{
				Left = 10, Top = 186, Width = 956, Height = 368, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, BorderStyle = BorderStyle.FixedSingle,
				BackColor = Theme.Input, ForeColor = Theme.Text, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true
			};
			this.list.Columns.Add(Txt.T("What"), 440);
			this.list.Columns.Add(Txt.T("Now"), 300);
			this.list.Columns.Add(Txt.T("Last change"), 90);
			this.list.Columns.Add(Txt.T("Record"), 96);
			// Without this the list flickers at every update.
			typeof(Control).GetProperty("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(this.list, true, null);
			p.Controls.Add(this.list);
		}

		private void BuildCar(Panel p)
		{
			this.scan = this.Btn(Txt.T("Scan the car"), 10, 10, 170, Theme.Blue, Color.White);
			this.scan.Click += delegate(object s, EventArgs e) { this.AskCar(); };
			p.Controls.Add(this.scan);
			this.withValues = new CheckBox { Left = 196, Top = 13, Width = 300, Height = 22, Text = Txt.T("Also read every value (takes a few minutes)"), ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
			p.Controls.Add(this.withValues);
			this.search = new CheckBox { Left = 504, Top = 13, Width = 326, Height = 22, Checked = true, Text = Txt.T("Also search for unlisted modules (about 1 minute)"), ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat };
			p.Controls.Add(this.search);
			this.saveCar = this.Btn(Txt.T("Save report"), 836, 10, 130, Theme.Card, Theme.Text);
			this.saveCar.Enabled = false;
			this.saveCar.Click += delegate(object s, EventArgs e) { this.SaveText("codes", "full-scan-" + ((this.pack.Code.Length > 0) ? this.pack.Code : "car"), ".txt", this.carReport.Text); };
			p.Controls.Add(this.saveCar);
			this.carReport = this.Box(p, 10, 48, 956, 506);
			this.carReport.Text = Txt.T("Asks every unit this car can have for its part number and its fault codes. Ignition on, engine off.");
		}

		private void BuildLookUp(Panel p)
		{
			p.Controls.Add(this.Lbl(Txt.T("Type a code (AD0C, 0405 or P0405) or words (position sensor). Works without a car."), 12, 12, 900, Theme.Text));
			this.lookFor = new TextBox { Left = 12, Top = 36, Width = 330, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Input, ForeColor = Theme.Text };
			p.Controls.Add(this.lookFor);
			this.found = this.Box(p, 10, 68, 956, 486);
			this.lookFor.TextChanged += delegate(object s, EventArgs e)
			{
				List<string> r = (this.lookFor.Text.Trim().Length < 3) ? new List<string>() : this.pack.LookUp(this.lookFor.Text, 500);
				this.found.Text = (r.Count > 0) ? string.Join(Environment.NewLine, r.ToArray()) + ((r.Count >= 500) ? Txt.F("{0}More than 500 found. Add a word.", Environment.NewLine) : "")
					: (this.lookFor.Text.Trim().Length < 3) ? "" : Txt.T("Nothing found.");
			};
		}

		// ---------------- asking ----------------

		protected override ILiveReader NewReader()
		{
			this.reader = new CarReader(this.tr, this.pack);
			if (this.scanFirst) { this.scanFirst = false; this.StartScan(); }
			else { this.AskModule(); }
			return this.reader;
		}

		private void AskModule()
		{
			this.EndCar();
			this.unit = null;
			this.rows.Clear();
			this.byRecord.Clear();
			this.changes.Clear();
			this.FillList();
			this.faults.Text = "";
			this.who.Text = "";
			this.resting = false;
			this.message = "";
			if (this.reader != null) { this.reader.Ask(new CarJob { Module = (CarModule)this.pick.SelectedItem }); }
		}

		private void AskCar()
		{
			if (!this.Reading) { MessageBox.Show(this, Txt.T("Press Start at the top first."), this.Text); return; }
			this.StartScan();
		}

		private void StartScan()
		{
			Recorder.Note("note", "Full scan started" + (this.withValues.Checked ? ", with all values" : ""));
			this.units = new List<CarUnit>();
			this.scanning = true;
			this.scan.Enabled = false;
			this.saveCar.Enabled = false;
			this.carReport.Text = Txt.T("Reading\u2026");
			this.reader.Ask(new CarJob { WithValues = this.withValues.Checked, Search = this.search.Checked });
			this.message = Txt.T("Scanning the car\u2026");
			this.resting = true;
		}

		private void EndCar()
		{
			if (!this.scanning) { return; }
			this.scanning = false;
			this.scan.Enabled = true;
			this.ShowCar(false);
		}

		protected override string Idle { get { return this.resting ? this.message : ""; } }

		protected override void OnEnded() { this.EndCar(); }

		// ---------------- showing ----------------

		protected override int Collect()
		{
			int n = 0;
			this.list.BeginUpdate();
			try { foreach (CarEvent e in this.reader.Take()) { n += this.Show(e); } }
			finally { this.list.EndUpdate(); }
			return n;
		}

		private int Show(CarEvent e)
		{
			if (e.Job.Module == null) { this.ShowCarEvent(e); return 0; }
			// Left over from the module that was picked before.
			if (this.scanning || e.Job.Module != this.pick.SelectedItem) { return 0; }
			if (e.Record != null) { this.ShowRecord(e); return 1; }
			if (e.Unit != null) { this.ShowUnit(e.Unit); }
			if (e.Text.Length > 0) { this.Log(Txt.F("Codes: {0}", e.Text)); }
			if (e.Done) { this.message = e.Text; this.resting = true; }
			if (e.Done && this.unit == null) { this.who.Text = e.Text; }
			return 0;
		}

		private void ShowUnit(CarUnit u)
		{
			this.unit = u;
			this.who.Text = u.Who() + ((u.Maybe.Count > 1) ? Txt.T(". Pick the type you have below it in the list.") : "");
			this.faults.Text = CarReport.Faults(u) + ((u.Note.Length > 0) ? u.Note : "");
			this.Log(Txt.F("Codes: {0}, {1} fault codes, raw {2}", u.Who(), u.Faults.List.Count, u.FaultsRaw));
			foreach (CarFault f in u.Faults.List) { this.Log("  " + f.Line()); }
		}

		private void ShowRecord(CarEvent e)
		{
			List<Row> r;
			if (!this.byRecord.TryGetValue(e.Record, out r))
			{
				r = new List<Row>();
				List<CarValue> vals = new List<CarValue>(e.Unit.Layout.Records[e.Record]);
				vals.AddRange(CarReport.Unnamed(vals, e.Layout));
				foreach (CarValue v in vals) { if (!v.Fits(e.Data)) { continue; } r.Add(new Row { Record = e.Record, Value = v }); }
				r.Add(new Row { Record = e.Record });
				this.byRecord[e.Record] = r;
				foreach (Row x in r) { this.Update(x, e, false); }
				this.rows.AddRange(r);
				foreach (Row x in r) { if (this.Wanted(x)) { this.list.Items.Add(this.Make(x)); } }
				this.ShowCount();
				if (e.Layout != null && e.Layout.UnknownIndex >= 0) { this.Log(Txt.F("Codes: record {0}: size of value {1} unknown, later values left out", e.Record, e.Layout.UnknownIndex)); }
				else if (e.Layout != null && e.Layout.ByteCount != e.Data.Length)
				{
					this.faults.AppendText(Txt.F("{0}Record {1} has {2} bytes but the BSI's table adds up to {3}: don't trust its values.", Environment.NewLine, e.Record, e.Data.Length, e.Layout.ByteCount));
				}
				return;
			}
			bool more = false;
			foreach (Row x in r) { more |= this.Update(x, e, true); }
			if (more && this.onlyChanged.Checked) { this.FillList(); }
		}

		// True when a row changed for the first time.
		private bool Update(Row x, CarEvent e, bool tell)
		{
			byte[] c = (x.Value == null) ? e.Data : x.Value.Cut(e.Data, e.Layout);
			if (tell && Same(c, x.Cut)) { return false; }
			string old = x.Now;
			x.Cut = c;
			x.Now = (x.Value == null) ? Hex.ToStr(c, c.Length) : x.Value.Text(c);
			if (!tell || x.Now == old) { return false; }
			bool first = x.Changed.Length == 0;
			x.Changed = e.At.ToString("HH:mm:ss");
			if (x.Value != null)
			{
				if (this.changes.Count >= 20000) { this.changes.RemoveRange(0, 2000); }
				this.changes.Add(e.At.ToString("HH:mm:ss.fff") + "  " + x.Value.Name + ": " + old + " -> " + x.Now);
			}
			if (x.Item != null)
			{
				x.Item.SubItems[1].Text = x.Now;
				x.Item.SubItems[2].Text = x.Changed;
				x.Item.ForeColor = Theme.Green;
			}
			return first;
		}

		private static bool Same(byte[] a, byte[] b)
		{
			if (a == null || b == null) { return a == b; }
			if (a.Length != b.Length) { return false; }
			for (int i = 0; i < a.Length; i++) { if (a[i] != b[i]) { return false; } }
			return true;
		}

		private bool Wanted(Row x)
		{
			if (this.onlyChanged.Checked && x.Changed.Length == 0) { return false; }
			string hay = (x.Record + " " + this.NameOf(x) + " " + x.Now).ToLowerInvariant();
			foreach (string w in this.filter.Text.ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
			{
				if (hay.IndexOf(w, StringComparison.Ordinal) < 0) { return false; }
			}
			return true;
		}

		private string NameOf(Row x)
		{
			if (x.Value == null) { return Txt.F("Whole record {0} in hex", x.Record); }
			return x.Value.Name + ((x.Value.Group.Length > 0) ? "   (" + x.Value.Group + ")" : "");
		}

		private ListViewItem Make(Row x)
		{
			ListViewItem it = new ListViewItem(new string[] { this.NameOf(x), x.Now, x.Changed, x.Record });
			it.ToolTipText = (x.Value == null) ? x.Now : x.Value.Name + "\n" + x.Now + ((x.Value.PsaName.Length > 0) ? Txt.F("\nPSA name: {0}", x.Value.PsaName) : "");
			if (x.Changed.Length > 0) { it.ForeColor = Theme.Green; }
			else if (x.Value == null || x.Now == Txt.T("not sent")) { it.ForeColor = Theme.Sub; }
			x.Item = it;
			return it;
		}

		private void FillList()
		{
			this.list.BeginUpdate();
			this.list.Items.Clear();
			List<ListViewItem> items = new List<ListViewItem>();
			foreach (Row x in this.rows)
			{
				if (this.Wanted(x)) { items.Add(this.Make(x)); }
				else { x.Item = null; }
			}
			this.list.Items.AddRange(items.ToArray());
			this.list.EndUpdate();
			this.ShowCount();
		}

		private void ShowCount()
		{
			this.count.Text = (this.list.Items.Count == this.rows.Count) ? (Txt.F("{0} values", this.rows.Count)) : (Txt.F("{0} of {1} values", this.list.Items.Count, this.rows.Count));
		}

		private void SaveModule()
		{
			if (this.unit == null) { MessageBox.Show(this, Txt.T("Nothing read yet."), this.Text); return; }
			StringBuilder sb = new StringBuilder();
			sb.AppendLine(this.unit.Who() + "  (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + ", " + (this.IsDemo ? Txt.T("DEMO, invented car") : Txt.T("read from the car")) + ")");
			sb.AppendLine().AppendLine(Txt.T("FAULT CODES")).AppendLine(this.faults.Text).AppendLine(Txt.T("VALUES"));
			foreach (Row x in this.rows) { sb.AppendLine(x.Record + "  " + this.NameOf(x) + ": " + x.Now); }
			if (this.changes.Count > 0) { sb.AppendLine().AppendLine(Txt.T("CHANGES")).AppendLine(string.Join(Environment.NewLine, this.changes.ToArray())); }
			this.SaveText("codes", ((this.pack.Code == "A0") ? "1007" : this.pack.Code) + "-" + this.unit.Module.Id, ".txt", sb.ToString());
		}

		// ---------------- whole car ----------------

		private void ShowCarEvent(CarEvent e)
		{
			if (!this.scanning || e.Record != null) { return; }
			if (e.Text.Length > 0) { this.message = Txt.F("Full scan. {0}", e.Text); }
			if (e.Unit != null)
			{
				this.units.Add(e.Unit);
				if (e.Unit.Answered) { this.Log(Txt.F("Codes: {0}, {1} fault codes, raw {2}", e.Unit.Who(), e.Unit.Faults.List.Count, e.Unit.FaultsRaw)); }
				this.ShowCar(false);
			}
			if (!e.Done) { return; }
			this.scanning = false;
			this.scan.Enabled = true;
			this.ShowCar(true);
			Recorder.Note("note", "Full scan finished");
			if (Recorder.CurrentPath.Length > 0) { this.Log(Txt.F("The scan is in the session {0}. Compare it with a later one in Tools > Sessions.", System.IO.Path.GetFileName(Recorder.CurrentPath))); }
			// Back to the module of the first page, so what it shows is live again.
			this.AskModule();
		}

		private void ShowCar(bool finished)
		{
			this.carReport.Text = CarReport.Car(this.units, finished, this.IsDemo ? Txt.T("DEMO, invented car") : (this.tr is ReplayTransport) ? Txt.T("from a recording") : Txt.T("read from the car"), this.pack, this.identity);
			this.saveCar.Enabled = this.units.Count > 0;
		}
	}

	internal static class CodesHelp
	{
		public static string For(CarPack p) { return Txt.Lines(Text) + p.KindsHelp() + (p.Private ? Txt.F("\n\nTHIS CAR'S PACK\n{0}\nIt is for your own use: please don't pass it on.", p.Source) : Txt.F("\n\nSOURCE\n{0}.", p.Source)); }

		private const string Text =
			"WHAT THIS IS\n" +
			"Every value, status and fault code the car's pack knows, for all units this model can have. The program shows what your car answers and leaves out what it doesn't have. It only reads: it can't clear a code, change a setting or move anything.\n" +
			"\n" +
			"FULL SCAN\n" +
			"- Asks every unit who it is and which fault codes it has, and writes a report: the most important things first, then everything.\n" +
			"- \"Also read every value\" takes a few minutes but lets you compare settings later (Tools > Sessions > What changed?).\n" +
			"- \"Also search for unlisted modules\" tries the other addresses PSA uses, for equipment that was added or that the pack doesn't list.\n" +
			"\n" +
			"FAULT CODES\n" +
			"- Permanent means the fault is there now. Intermittent means it was there before. Pending means it was seen but isn't confirmed. Many body units don't say which it is.\n" +
			"- P is engine and gearbox, C brakes and steering, B body, U messages between units. The two digits after the dash say what kind of fault it is.\n" +
			"- Body units of 2004 to 2010 cars use four digits of PSA's own numbering.\n" +
			"\n" +
			"VALUES\n" +
			"- Green means it changed since you opened the unit. \"Only values that changed\" is the quickest way to find what a switch does: tick it, then press the switch.\n" +
			"- Live records are read all the time. Settings and identification are read once; press Stop and Start to read them again.\n" +
			"- \"No text known\" and \"Unnamed value\" mean the car sends it but nobody has written down what it means.\n" +
			"\n" +
			"IF A PART NUMBER ISN'T KNOWN\n" +
			"The program then uses the most general description it has. Most values will still fit, but compare a few with what you can see on the car before you trust them.\n" +
			"\n" +
			"IGNITION\n" +
			"Most units only answer with the ignition on. Don't leave the window running with the engine off: it keeps the car awake and drains the battery.";
	}
}
