// The "Locking" window: live locking values of the BSI, guided relock test, BSI details and help. GPL-3.0.
// It only reads. The reading itself is in Locking.cs (LockReader); the frame is LiveForm.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace ZoneTool
{
	internal class LockForm : LiveForm
	{
		private readonly ITransport tr;
		private readonly DemoLocks demo;

		private LockReader reader;
		private LockBsi bsi;
		private LockChanges changes = new LockChanges();
		private readonly List<LockSample> all = new List<LockSample>();
		private LockSample last;

		private LockTest test = new LockTest();
		private int step;
		private List<LockSample> taking;

		private readonly Dictionary<int, Label> cells = new Dictionary<int, Label>();
		private TextBox events;
		private Label liveNote;
		private Label stepText;
		private Label testNote;
		private Button start;
		private Button skip;
		private readonly Button[] ended = new Button[2];
		private Button saveReport;
		private TextBox report;
		private readonly TextBox module;

		public LockForm(ITransport tr, bool isDemo, Action<string> log)
			: base(Txt.T("Central locking (BSI)"), new string[] { Txt.T("Live values"), Txt.T("Locking test"), Txt.T("BSI and settings"), Txt.T("Car relocks itself?") }, isDemo, log)
		{
			this.demo = isDemo ? new DemoLocks() : null;
			this.tr = isDemo ? this.demo : tr;
			if (isDemo) { this.AddDemoButtons(new string[] { Txt.T("Demo: remote lock"), Txt.T("Demo: remote unlock"), Txt.T("Demo: key, left door") }, this.demo.Press); }
			this.BuildLive(this.Pages[0]);
			this.BuildTest(this.Pages[1]);
			this.module = this.Box(this.Pages[2], 10, 10, 956, 544);
			this.HelpPage(this.Pages[3], Txt.Lines(LockHelp.Text));
			this.ShowModule();
			this.ResetTest();
		}

		private void BuildLive(Panel p)
		{
			string[] heads = new string[] { Txt.T("Remote and requests"), Txt.T("Orders and locks"), Txt.T("Doors and protection") };
			for (int c = 0; c < 3; c++)
			{
				int x = 12 + c * 322;
				this.Head(p, heads[c], x, 10, 300);
				for (int i = 0; i < LockSignal.Columns[c].Length; i++)
				{
					LockSignal s = LockSignal.Columns[c][i];
					int y = 32 + i * 25;
					p.Controls.Add(this.Lbl(s.Name, x, y + 3, 162, Theme.Text));
					this.cells[s.Index] = this.Cell(p, x + 164, y, 144, 22);
				}
			}
			this.liveNote = this.Lbl(Txt.T("On the 1007, left and right door are the sliding doors. \"Info 2\" and \"info 3\" come from the switch inside the lock. Watch which one is on when that lock is shut."), 12, 312, 952, Theme.Sub);
			p.Controls.Add(this.liveNote);
			this.Head(p, Txt.T("Changes"), 12, 336, 300);
			this.events = this.Box(p, 10, 356, 956, 162);
			Button save = this.Btn(Txt.T("Save recording (.csv)"), 10, 526, 180, Theme.Card, Theme.Text);
			save.Click += delegate(object s, EventArgs e)
			{
				if (this.all.Count == 0) { MessageBox.Show(this, Txt.T("Nothing recorded yet."), this.Text); return; }
				this.SaveText("locking", "locking-recording", ".csv", LockCsv.Build(this.all));
			};
			p.Controls.Add(save);
			p.Controls.Add(this.Lbl(Txt.T("Very short orders can fall between two readings. Don't leave this running: it keeps the car awake and drains the battery."), 204, 532, 762, Theme.Sub));
		}

		private void BuildTest(Panel p)
		{
			Label intro = this.Lbl(Txt.T(LockHelp.Before), 12, 8, 950, Theme.Text);
			intro.Height = 66;
			p.Controls.Add(intro);
			this.stepText = this.Lbl("", 12, 80, 950, Theme.Cyan);
			this.stepText.Height = 24;
			this.stepText.Font = this.Big;
			p.Controls.Add(this.stepText);
			this.start = this.Btn(Txt.T("Start this step"), 12, 110, 150, Theme.Blue, Color.White);
			this.start.Click += delegate(object s, EventArgs e) { this.StartStep(); };
			p.Controls.Add(this.start);
			for (int i = 0; i < 2; i++)
			{
				bool open = i == 1;
				this.ended[i] = this.Btn(open ? Txt.T("Done: car is UNLOCKED") : Txt.T("Done: car is LOCKED"), 170 + i * 188, 110, 180, Theme.Blue, Color.White);
				this.ended[i].Click += delegate(object s, EventArgs e) { this.FinishStep(open); };
				p.Controls.Add(this.ended[i]);
			}
			this.skip = this.Btn(Txt.T("Skip step"), 546, 110, 100, Theme.Card, Theme.Text);
			this.skip.Click += delegate(object s, EventArgs e) { this.taking = null; this.Next(Txt.F("Step {0} skipped.", this.step + 1)); };
			p.Controls.Add(this.skip);
			Button again = this.Btn(Txt.T("Start over"), 654, 110, 100, Theme.Card, Theme.Text);
			again.Click += delegate(object s, EventArgs e) { this.ResetTest(); };
			p.Controls.Add(again);
			this.saveReport = this.Btn(Txt.T("Save report"), 762, 110, 110, Theme.Card, Theme.Text);
			this.saveReport.Click += delegate(object s, EventArgs e) { this.SaveText("locking", "locking-test", ".txt", this.report.Text); };
			p.Controls.Add(this.saveReport);
			this.testNote = this.Lbl("", 12, 146, 950, Theme.Amber);
			this.testNote.Height = 34;
			p.Controls.Add(this.testNote);
			this.report = this.Box(p, 10, 184, 956, 370);
		}

		// ---------------- reading ----------------

		protected override ILiveReader NewReader()
		{
			this.changes = new LockChanges();
			this.last = null;
			this.reader = new LockReader(this.tr);
			return this.reader;
		}

		protected override int Collect()
		{
			LockBsi b = this.reader.Bsi;
			if (b != null && b != this.bsi)
			{
				this.bsi = b;
				// Another table means other columns: never mix them in one recording.
				this.all.Clear();
				this.Log(b.Short() + ", C8 " + b.C8Bytes + " bytes, table " + b.C8.ByteCount);
				if (b.LengthProblem().Length > 0)
				{
					this.liveNote.Text = b.LengthProblem();
					this.liveNote.ForeColor = Theme.Amber;
					this.Log(b.LengthProblem());
				}
				this.ShowModule();
			}
			List<LockSample> news = this.reader.Take();
			StringBuilder sb = new StringBuilder();
			foreach (LockSample s in news)
			{
				List<string> ch = this.changes.Add(s);
				if (this.last == null) { this.Log(Txt.F("Locking, first reading: C8={0}", Hex.ToStr(s.Raw, s.Raw.Length))); }
				this.last = s;
				Keep(this.all, s);
				if (ch.Count > 0)
				{
					string line = s.At.ToString("HH:mm:ss.fff") + "  " + string.Join(", ", ch.ToArray());
					sb.AppendLine(line);
					this.Log(Txt.F("Locking {0}", line));
				}
				if (this.taking != null) { this.taking.Add(s); }
			}
			AddLines(this.events, sb.ToString());
			if (news.Count > 0) { this.ShowCells(); }
			return news.Count;
		}

		private void ShowCells()
		{
			foreach (KeyValuePair<int, Label> c in this.cells)
			{
				MappedLayout.Item it = this.last.Layout.Find(c.Key);
				int? v = this.last.Get(c.Key);
				ShowCell(c.Value, (it == null) ? Txt.T("not sent") : LockSignal.Word(it.Param, v), it != null && it.Param.Len == 1 && v == 1);
			}
		}

		private void ShowModule()
		{
			this.module.Text = (this.IsDemo ? (Txt.F("Demo mode: an invented BSI. Nothing here says anything about your car.{0}{1}", Environment.NewLine, Environment.NewLine)) : "")
				+ ((this.bsi == null) ? Txt.T("Not read yet.") : this.bsi.Describe());
		}

		// ---------------- guided test ----------------

		private void ResetTest()
		{
			this.test = new LockTest();
			this.step = 0;
			this.taking = null;
			this.report.Text = "";
			this.testNote.Text = "";
			this.ShowStep();
		}

		private void ShowStep()
		{
			bool done = this.step >= LockTest.Steps.Length, on = this.taking != null;
			this.stepText.Text = done ? Txt.T("Test finished. The result is below.") : (Txt.F("Step {0} of {1}: {2}", this.step + 1, LockTest.Steps.Length, Txt.T(LockTest.Steps[this.step])));
			this.start.Enabled = !done && !on;
			this.skip.Enabled = !done;
			foreach (Button b in this.ended) { b.Enabled = on; }
			this.saveReport.Enabled = this.report.TextLength > 0;
		}

		private void Note(string s, Color c)
		{
			this.testNote.ForeColor = c;
			this.testNote.Text = s;
		}

		private void StartStep()
		{
			if (!this.Reading || this.last == null) { this.Note("The app isn't reading the BSI. Switch the ignition on and press Start at the top first.", Theme.Amber); return; }
			this.taking = new List<LockSample>();
			this.Note("Recording. Do the step now, then press the button that says how the car ended up.", Theme.Cyan);
			this.ShowStep();
		}

		private void FinishStep(bool unlocked)
		{
			List<LockSample> s = this.taking;
			this.taking = null;
			string problem = this.test.Record(this.step, s, unlocked);
			if (problem.Length > 0)
			{
				this.Note(problem, Theme.Amber);
				this.ShowStep();
				return;
			}
			this.Next(Txt.F("Step {0} recorded.", this.step + 1));
		}

		private void Next(string note)
		{
			this.step++;
			this.Note(note, Theme.Green);
			this.report.Text = this.test.Report(this.bsi, this.IsDemo ? Txt.T("DEMO, invented car") : Txt.T("read from the car"));
			if (this.step >= LockTest.Steps.Length)
			{
				foreach (string f in this.test.Findings()) { this.Log(Txt.F("Locking test: {0}", f)); }
			}
			this.ShowStep();
		}
	}

	internal static class LockHelp
	{
		public const string Before =
			"BEFORE YOU START: open one door window fully and leave it open, with the laptop cable through it. Shut both doors, the boot and the fuel flap. Stay outside with the key in your hand. " +
			"Connect with the ignition on, then switch it off and take the key out: the remote doesn't work with the ignition on. " +
			"Never press LOCK twice while someone is inside: that deadlocks the car, and then the doors don't open from inside either. The app only listens; you operate the car.";

		public const string Text =
			"WHAT PROBABLY HAPPENS\n" +
			"The BSI (the car's central computer) orders all locks to open. If one lock doesn't move, or doesn't report the right position, the BSI can lock the car again at once. " +
			"A front lock's signal also counts as a request to lock: a lock that stays shut, or keeps saying so, may itself be what makes the BSI lock again. \"Reason for locking\" 2 (door lock) right after the relock would point to that; 64 is the normal 30 second relock. " +
			"Turning and holding the key moves the left lock by hand, so that can work while the remote doesn't. This is a deduction from the symptoms and from similar cases, not a Peugeot fault table.\n" +
			"\n" +
			"WHAT IS NORMAL (owner's handbook)\n" +
			"- Fast flashing of the indicators for about 2 seconds means UNLOCKED. Steady light for about 2 seconds means locked.\n" +
			"- If you unlock and open no door within 30 seconds, the car locks itself again. Relocking after a second or so is something else.\n" +
			"- The red light on the inside button flashes when the car was locked or deadlocked from outside. The button then does nothing, by design. Steady red means locked from inside.\n" +
			"- The remote doesn't work while the ignition is on.\n" +
			"\n" +
			"CHECK IN THIS ORDER (cheap and easy first)\n" +
			"1. Battery of the car. Weak voltage makes lock motors weak.\n" +
			"2. Listen. Press unlock on the remote and stand at each door in turn. The door that stays silent or sounds weak is the suspect.\n" +
			"3. Contacts. Clean the contact plates in the door opening and on the door edge with alcohol, no sandpaper. The sliding doors get their power and signals through them.\n" +
			"4. Run the locking test on the second page and read which lock didn't report a change.\n" +
			"5. That door's lock: free and lubricate the mechanism. Owners of other Peugeots cured the same relocking this way or with a new lock (407: driver's door, 207: a rear door, 206: lubrication).\n" +
			"6. Locking actuator of that door (Peugeot 6615.36, same part left and right on the 1007).\n" +
			"7. Fuse, relay and wiring of the locks when no door reacts at all.\n" +
			"8. BSI last. On the club forum a 2009 1007 with the same fault was not cured by a BSI reset or by cleaning the contacts; no cure was posted.\n" +
			"\n" +
			"MANY TRIES IN A ROW\n" +
			"The BSI can pause the locks to protect them from overheating. While that lasts it ignores every command. See \"Lock overheat pause\" on the first page, and wait before you go on.\n" +
			"\n" +
			"RESYNCHRONISE THE REMOTE (handbook)\n" +
			"Only useful when the car doesn't react to the remote at all. Ignition off, wait 1 minute. Ignition on, and within 10 seconds hold a button of the remote for at least 5 seconds. Ignition off, wait 1 minute.\n" +
			"\n" +
			"FAULT CODES\n" +
			"Close this window and open Tools > All fault codes and values. No stored code doesn't mean no fault.\n" +
			"\n" +
			"SOURCES\n" +
			"1007 handbook (cmonofr.com), club1007.net, forum-peugeot.com, feline207.net, PSA-RE (names of the BSI values). Owner reports are single cases, not statistics.";
	}
}
