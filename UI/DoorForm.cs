// The "Sliding doors" window: live values, guided test, module identification and help. GPL-3.0.
// It only reads. The reading itself is in Doors.cs (DoorReader); the frame is LiveForm.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace ZoneTool
{
	internal class DoorForm : LiveForm
	{
		private readonly ITransport tr;
		private readonly Module mod;
		private readonly DemoDoors demo;

		private DoorReader reader;
		private DoorIdent ident;
		private DoorChanges changes = new DoorChanges();
		private readonly List<DoorSample> all = new List<DoorSample>();
		private DoorSample last;

		private DoorTest test = new DoorTest();
		private int step;
		private List<DoorSample> taking;
		private DateTime takingUntil;
		private bool? shutIsActive;

		private readonly Label[,] cells = new Label[DoorSignal.All.Length, 2];
		private TextBox events;
		private Label stepText;
		private Label testNote;
		private Button record;
		private TextBox report;
		private Button saveReport;
		private readonly TextBox module;

		// Part number and door contact meaning found by the test, for the caller to keep; null = nothing new.
		public string LearnedPart;
		public bool LearnedShutIsActive;

		public DoorForm(ITransport tr, Module mod, bool isDemo, Action<string> log)
			: base(Txt.T("Sliding doors (MDPLC)"), new string[] { Txt.T("Live values"), Txt.T("Door test"), Txt.T("Module"), Txt.T("Door won't move?") }, isDemo, log)
		{
			this.demo = isDemo ? new DemoDoors() : null;
			this.tr = isDemo ? this.demo : tr;
			this.mod = mod;
			if (isDemo) { this.AddDemoButtons(new string[] { Txt.T("Demo: move left door"), Txt.T("Demo: move right door") }, this.demo.Toggle); }
			this.BuildLive(this.Pages[0]);
			this.BuildTest(this.Pages[1]);
			this.module = this.Box(this.Pages[2], 10, 10, 956, 544);
			this.HelpPage(this.Pages[3], Txt.Lines(DoorHelp.Text));
			this.ShowModule();
		}

		private void BuildLive(Panel p)
		{
			string[] heads = new string[] { Txt.T("Value"), Txt.T("Left door"), Txt.T("Right door"), Txt.T("What to expect") };
			int[] x = new int[] { 12, 190, 350, 520 };
			for (int i = 0; i < 4; i++)
			{
				this.Head(p, heads[i], x[i], 10, 160);
			}
			for (int i = 0; i < DoorSignal.All.Length; i++)
			{
				int y = 34 + i * 32;
				p.Controls.Add(this.Lbl(DoorSignal.All[i].Name, x[0], y + 5, 172, Theme.Text));
				for (int side = 0; side < 2; side++)
				{
					this.cells[i, side] = this.Cell(p, x[1 + side], y, 150, 26);
				}
				Label hint = this.Lbl(DoorSignal.All[i].Hint, x[3], y - 1, 448, Theme.Sub);
				hint.Height = 30;
				hint.AutoEllipsis = false;
				hint.TextAlign = ContentAlignment.MiddleLeft;
				p.Controls.Add(hint);
			}
			this.Head(p, Txt.T("Changes"), 12, 332, 300);
			this.events = this.Box(p, 10, 354, 956, 162);
			Button saveCsv = this.Btn(Txt.T("Save recording (.csv)"), 10, 526, 180, Theme.Card, Theme.Text);
			saveCsv.Click += delegate(object s, EventArgs e) { this.SaveRecording(); };
			p.Controls.Add(saveCsv);
			p.Controls.Add(this.Lbl(Txt.T("(3x) = seen changing three times. The app looks several times a second, so very short or fast changes can be missed."), 204, 532, 762, Theme.Sub));
		}

		private void BuildTest(Panel p)
		{
			Label intro = this.Lbl(Txt.T("This checks that each door contact follows its door. Use the doors as you always do; the app doesn't move them. Keep hands and people clear of a moving door."), 12, 10, 950, Theme.Text);
			intro.Height = 34;
			p.Controls.Add(intro);
			this.stepText = this.Lbl("", 12, 54, 950, Theme.Cyan);
			this.stepText.Height = 26;
			this.stepText.Font = this.Big;
			p.Controls.Add(this.stepText);
			this.record = this.Btn(Txt.T("Record this step"), 12, 88, 170, Theme.Blue, Color.White);
			this.record.Click += delegate(object s, EventArgs e) { this.StartStep(); };
			p.Controls.Add(this.record);
			Button again = this.Btn(Txt.T("Start over"), 190, 88, 110, Theme.Card, Theme.Text);
			again.Click += delegate(object s, EventArgs e) { this.ResetTest(); };
			p.Controls.Add(again);
			this.saveReport = this.Btn(Txt.T("Save report"), 308, 88, 120, Theme.Card, Theme.Text);
			this.saveReport.Click += delegate(object s, EventArgs e) { this.SaveText("doors", "door-test", ".txt", this.report.Text); };
			p.Controls.Add(this.saveReport);
			this.testNote = this.Lbl("", 12, 124, 950, Theme.Amber);
			this.testNote.Height = 52;
			p.Controls.Add(this.testNote);
			this.report = this.Box(p, 10, 180, 956, 374);
			this.ResetTest();
		}

		// ---------------- reading ----------------

		protected override ILiveReader NewReader()
		{
			this.changes = new DoorChanges();
			this.last = null;
			this.reader = new DoorReader(this.tr, this.mod);
			return this.reader;
		}

		protected override int Collect()
		{
			DoorIdent id = this.reader.Ident;
			if (id != null && this.ident != id)
			{
				this.ident = id;
				this.shutIsActive = this.IsDemo ? null : DoorMemory.ShutIsActive(Cfg.DoorShut, id.Ref);
				this.Log("MDPLC: " + id.Short());
				this.ShowModule();
			}
			List<DoorSample> news = this.reader.Take();
			StringBuilder sb = new StringBuilder();
			foreach (DoorSample s in news)
			{
				List<string> ch = this.changes.Add(s);
				if (this.last == null) { this.Log("MDPLC first reading: " + s.Raw()); }
				this.last = s;
				Keep(this.all, s);
				if (ch.Count > 0)
				{
					string line = s.At.ToString("HH:mm:ss.fff") + "  " + string.Join(", ", ch.ToArray());
					sb.AppendLine(line);
					this.Log("MDPLC " + line + "  [" + s.Raw() + "]");
				}
				if (this.taking != null) { this.taking.Add(s); }
			}
			AddLines(this.events, sb.ToString());
			if (news.Count > 0) { this.ShowCells(); }
			if (this.taking != null && (this.taking.Count >= DoorTest.PerStep || DateTime.Now > this.takingUntil)) { this.FinishStep(); }
			return news.Count;
		}

		protected override void OnEnded() { if (this.taking != null) { this.FinishStep(); } }

		private void ShowCells()
		{
			for (int i = 0; i < DoorSignal.All.Length; i++)
			{
				for (int side = 0; side < 2; side++)
				{
					bool? v = this.last.Get(i, side == 1);
					string w = (i == DoorSignal.Contact && v.HasValue) ? DoorMemory.DoorWord(v.Value, this.shutIsActive) : DoorSample.Word(i, v);
					int n = this.changes.Count[i, side];
					ShowCell(this.cells[i, side], w + ((n > 0) ? ("  (" + n + "x)") : ""), v == true);
				}
			}
		}

		private void ShowModule()
		{
			StringBuilder sb = new StringBuilder();
			if (this.IsDemo)
			{
				sb.AppendLine(Txt.T("Demo mode: there is no module to identify. These are two invented doors."));
			}
			else if (this.ident == null)
			{
				sb.AppendLine(Txt.T("Not identified yet."));
			}
			else
			{
				sb.AppendLine(Txt.F("Part number (product)   {0}", DoorIdent.Fmt(this.ident.Product)));
				sb.AppendLine(Txt.F("Hardware number         {0}", DoorIdent.Fmt(this.ident.Hardware)));
				sb.AppendLine(Txt.F("Supplier                {0}", this.ident.Supplier));
				sb.AppendLine(Txt.F("Software version        {0}", this.ident.Software ?? "?"));
				sb.AppendLine(Txt.F("Calibration version     {0}", this.ident.Calibration ?? "?"));
				sb.AppendLine(Txt.F("Diagnostic index        {0}", this.ident.DiagIndex ?? "?"));
				sb.AppendLine();
				sb.AppendLine(this.ident.Trust());
				sb.AppendLine();
				sb.AppendLine(Txt.F("Door contact: {0}", this.shutIsActive.HasValue ? (Txt.F("the door test found that {0}", this.shutIsActive.Value ? Txt.T("on means shut, the opposite of what was expected.") : Txt.T("on means open, as expected."))) : Txt.T("not tested yet on this module. Shown as expected: on means open.")));
				sb.AppendLine();
				sb.AppendLine(Txt.F("Raw answer (record 80): {0}", this.ident.Raw));
			}
			sb.AppendLine();
			sb.AppendLine(Txt.T("Record layout: sliding door module of the full CAN 1007, seen working on a 2009 car."));
			this.module.Text = sb.ToString();
		}

		// ---------------- guided test ----------------

		private void ResetTest()
		{
			this.test = new DoorTest();
			this.step = 0;
			this.taking = null;
			this.report.Text = "";
			this.testNote.Text = "";
			this.ShowStep();
		}

		private void ShowStep()
		{
			bool done = this.step >= DoorTest.Steps.Length;
			this.stepText.Text = done ? Txt.T("Test finished.") : (Txt.F("Step {0} of 3: {1}", this.step + 1, Txt.T(DoorTest.Steps[this.step])));
			this.record.Enabled = !done && this.taking == null;
			this.saveReport.Enabled = this.report.TextLength > 0;
		}

		private void Note(string s, Color c)
		{
			this.testNote.ForeColor = c;
			this.testNote.Text = s;
		}

		private void StartStep()
		{
			if (!this.Reading || this.last == null) { this.Note("The app isn't reading the door module. Press Start at the top first.", Theme.Amber); return; }
			this.taking = new List<DoorSample>();
			this.takingUntil = DateTime.Now.AddSeconds(8);
			this.Note("Recording, keep the doors still\u2026", Theme.Cyan);
			this.ShowStep();
		}

		private void FinishStep()
		{
			List<DoorSample> s = this.taking;
			this.taking = null;
			string problem = this.test.Record(this.step, s);
			if (problem.Length > 0)
			{
				this.Note(problem, Theme.Amber);
			}
			else
			{
				this.step++;
				this.report.Text = this.test.Report(this.ident, (this.IsDemo) ? Txt.T("DEMO, invented doors") : Txt.T("read from the car"));
				this.Note("Step " + this.step + " recorded.", Theme.Green);
				if (this.test.Done)
				{
					bool good = this.test.ShutIsActive.HasValue;
					this.Note(this.test.Verdict + ((this.IsDemo) ? " (Demo: this says nothing about your car.)" : ""), good ? Theme.Green : Theme.Amber);
					this.Log(Txt.F("MDPLC door test: {0}", this.test.Verdict));
					if (good)
					{
						this.shutIsActive = this.test.ShutIsActive;
						if (!this.IsDemo && this.ident != null && this.ident.Ref != null)
						{
							this.LearnedPart = this.ident.Ref;
							this.LearnedShutIsActive = this.test.ShutIsActive.Value;
						}
						this.ShowModule();
					}
				}
			}
			this.ShowStep();
		}

		private void SaveRecording()
		{
			if (this.all.Count == 0) { MessageBox.Show(this, Txt.T("Nothing recorded yet."), this.Text); return; }
			this.SaveText("doors", "door-recording", ".csv", DoorCsv.Build(this.all));
		}
	}

	internal static class DoorCsv
	{
		public static string Build(List<DoorSample> list)
		{
			StringBuilder sb = new StringBuilder("time;C0;C2");
			foreach (DoorSignal s in DoorSignal.All) { sb.Append(";left " + s.Name.ToLowerInvariant() + ";right " + s.Name.ToLowerInvariant()); }
			sb.AppendLine();
			foreach (DoorSample x in list)
			{
				sb.Append(x.At.ToString("HH:mm:ss.fff") + ";" + Hex.ToStr(x.C0, 4) + ";" + ((x.C2 == null) ? "" : Hex.ToStr(x.C2, 2)));
				for (int i = 0; i < DoorSignal.All.Length; i++)
				{
					for (int side = 0; side < 2; side++)
					{
						bool? v = x.Get(i, side == 1);
						sb.Append(v.HasValue ? (v.Value ? ";1" : ";0") : ";");
					}
				}
				sb.AppendLine();
			}
			return sb.ToString();
		}
	}

	internal static class DoorHelp
	{
		public const string Text =
			"IS IT MEANT TO REFUSE?\n" +
			"The electric controls don't work above 5 km/h, after an impact, or when the car is deadlocked. An open fuel cap also cuts off electric opening. " +
			"An obstacle makes a closing door open again, and makes an opening door stop. The doors are rated for slopes up to 20%.\n" +
			"\n" +
			"CHECK IN THIS ORDER (cheap and easy first)\n" +
			"1. Battery. A weak battery can stop both doors. After a battery disconnect, do the reset below.\n" +
			"2. Contacts. Clean the contact plates in the door opening and on the door edge with alcohol. Don't use sandpaper: owners report a silver coating.\n" +
			"3. Outside handle. It must spring back fully. If it sticks, free it with a lubricant.\n" +
			"4. Fuel flap. One owner's left door failed now and then because of a bad fuel flap contact, with no fault code stored.\n" +
			"5. Rails and rollers. Look for dirt, wear or damage. Extra resistance looks like an obstacle to the module.\n" +
			"6. Door contact. Run the door test. If one contact doesn't follow its door, look at that lock and its contact first.\n" +
			"7. Locking actuator. Owners fixed doors that only worked sometimes by replacing it (Peugeot 6615.36, same part left and right).\n" +
			"8. Module last. In the one swap we found, a new module and a used motor did not cure the car.\n" +
			"\n" +
			"WHAT THE LIVE VALUES CAN TELL YOU\n" +
			"- Switch stays Off while you press it: the order never reaches the module. Look at the switch, its wiring or the contact plates.\n" +
			"- Switch shows Pressed but nothing else changes: the module refuses. See the top of this page, then the door contact.\n" +
			"- Motor goes On but the door doesn't move: look at the motor, clutch, cable or fuses.\n" +
			"- Position signals never change when you slide the door slowly by hand: look at the position sensor or its wiring.\n" +
			"- Door shuts, then opens again: watch whether the door contact goes to Shut.\n" +
			"- Door stands fully open but \"Fully open contact\" stays No: look at that contact at the end of the rail.\n" +
			"These are deductions from how the system works, not Peugeot's fault tables.\n" +
			"\n" +
			"RESET (from the owner's handbook, no diagnostic tool needed)\n" +
			"Start the engine. Open the door fully by hand, then shut it fully by hand. Do this for each door.\n" +
			"\n" +
			"FAULT CODES\n" +
			"Close this window and open Tools > All fault codes and values. It also shows the time the lock needs between its two notches and the motor voltage of each door. No stored code doesn't mean no fault.\n" +
			"\n" +
			"If the doors stop reacting while this window is reading, press Stop: we don't know how every module behaves during a diagnostic session.\n" +
			"\n" +
			"SOURCES\n" +
			"1007 handbook copies (cmonofr.com, mycarusermanual.com), 2005 UK brochure, owner reports (forum-peugeot.com, forum-auto.matmut.fr, autozine.nl), " +
			"Citro\u00ebn C8 training dossier (educauto.org). Owner reports are single cases, not statistics.";
	}
}
