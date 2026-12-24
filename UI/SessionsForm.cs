// "Sessions": every conversation with a car, saved by itself. Read, replay, compare or share it. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ZoneTool
{
	internal class SessionsForm : Form
	{
		private readonly ListView list;
		private readonly TextBox text;
		private readonly Action<string> log;
		private readonly List<Button> buttons = new List<Button>();
		private readonly List<string> added = new List<string>();
		private bool working;

		// Set when the user wants to replay one; the main window does it.
		public Session Replay;

		public SessionsForm(Action<string> log)
		{
			this.log = log;
			this.Text = Txt.T("Sessions");
			base.ClientSize = new Size(1000, 660);
			base.FormBorderStyle = FormBorderStyle.FixedDialog;
			base.MaximizeBox = false;
			base.MinimizeBox = false;
			base.ShowInTaskbar = false;
			base.StartPosition = FormStartPosition.CenterParent;
			this.Font = new Font(Plat.UiFont, 9f);
			this.BackColor = Theme.Bg;
			this.ForeColor = Theme.Text;
			base.Controls.Add(new Label { Left = 12, Top = 10, Width = 976, Height = 18, ForeColor = Theme.Sub, Text = Txt.T("Every connection is saved by itself, with each question, answer and time. Pick one, or two (hold Ctrl) to see what changed between them.") });
			this.list = new ListView
			{
				Left = 12, Top = 32, Width = 976, Height = 190, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, BorderStyle = BorderStyle.FixedSingle,
				BackColor = Theme.Input, ForeColor = Theme.Text, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true
			};
			this.list.Columns.Add(Txt.T("When"), 130);
			this.list.Columns.Add(Txt.T("Car"), 300);
			this.list.Columns.Add(Txt.T("Read from"), 270);
			this.list.Columns.Add(Txt.T("Length"), 80);
			this.list.Columns.Add(Txt.T("Answers"), 90);
			this.list.Columns.Add("", 90);
			this.list.SelectedIndexChanged += delegate(object s, EventArgs e) { this.SetButtons(); };
			Theme.DarkList(this.list, delegate(ListViewItem it, int c) { return false; });
			this.list.DoubleClick += delegate(object s, EventArgs e) { this.ShowReport(); };
			base.Controls.Add(this.list);
			string[] names = new string[] { Txt.T("Show report"), Txt.T("What changed?"), Txt.T("Replay in the program"), Txt.T("Copy without VIN\u2026"), Txt.T("Open a file\u2026"), Txt.T("Open the folder") };
			Action[] run = new Action[] { this.ShowReport, this.Compare, this.StartReplay, this.Share, this.OpenFile, this.OpenFolder };
			for (int i = 0; i < names.Length; i++)
			{
				Action a = run[i];
				bool main = i < 3;
				Button b = new Button { Text = names[i], Left = 12 + i * 163, Top = 232, Width = 157, Height = 28, FlatStyle = FlatStyle.Flat, BackColor = main ? Theme.Blue : Theme.Card, ForeColor = Color.White, Cursor = Cursors.Hand };
				b.FlatAppearance.BorderSize = 0;
				b.EnabledChanged += delegate(object s, EventArgs e) { b.BackColor = (main && b.Enabled) ? Theme.Blue : Theme.Card; };
				b.Click += delegate(object s, EventArgs e) { a(); };
				base.Controls.Add(b);
				this.buttons.Add(b);
			}
			this.text = new TextBox { Left = 12, Top = 272, Width = 976, Height = 340, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Input, ForeColor = Theme.Text, Font = Theme.Mono(9f) };
			base.Controls.Add(this.text);
			Button save = new Button { Text = Txt.T("Save this text"), Left = 831, Top = 620, Width = 157, Height = 28, FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text };
			save.FlatAppearance.BorderSize = 0;
			save.Click += delegate(object s, EventArgs e) { this.SaveText(); };
			base.Controls.Add(save);
			this.text.Text = Txt.T("Pick a session above.");
			base.Load += delegate(object s, EventArgs e) { Theme.Fit(this); };
			this.Fill();
		}

		private void Fill()
		{
			List<Session> all = new List<Session>();
			List<string> files = new List<string>(this.added);
			try { if (Directory.Exists(Session.Folder)) { files.AddRange(Directory.GetFiles(Session.Folder, "*" + Session.Extension)); } }
			catch (Exception ex) { this.text.Text = ex.Message; }
			foreach (string f in files)
			{
				if (all.Exists(delegate(Session x) { return x.Path == f; })) { continue; }
				try { all.Add(Session.Load(f, true)); }
				catch (Exception ex) { this.log(Txt.F("Session {0}: {1}", Path.GetFileName(f), ex.Message)); }
			}
			all.Sort(delegate(Session a, Session b) { return b.Started.CompareTo(a.Started); });
			this.list.BeginUpdate();
			this.list.Items.Clear();
			foreach (Session s in all)
			{
				string mark = (s.Path == Recorder.CurrentPath && Recorder.On) ? Txt.T("going on now") : s.Demo ? "demo" : s.Shared ? Txt.T("VIN hidden") : "";
				TimeSpan t = TimeSpan.FromMilliseconds(s.LengthMs);
				this.list.Items.Add(new ListViewItem(new string[] { s.Started.ToString("yyyy-MM-dd HH:mm"), (s.CarName.Length > 0) ? s.CarName : "not recognised", s.Source, ((int)t.TotalMinutes) + ":" + t.Seconds.ToString("00"), s.Count.ToString(), mark }) { Tag = s.Path, ToolTipText = s.Path });
			}
			this.list.EndUpdate();
			if (this.list.Items.Count == 0) { this.text.Text = Txt.F("No sessions yet. Connect to a car and run a full scan: the session is saved by itself in {0}", Session.Folder); }
			else { this.list.Items[0].Selected = true; }
			this.SetButtons();
		}

		private void SetButtons()
		{
			int n = this.list.SelectedItems.Count;
			for (int i = 0; i < 4; i++) { this.buttons[i].Enabled = !this.working && n == ((i == 1) ? 2 : 1); }
			this.buttons[4].Enabled = !this.working;
		}

		private Session Picked(int i) { return Session.Load((string)this.list.SelectedItems[i].Tag, false); }

		// Decoding a long session can take a few seconds.
		private void Work(Func<string> make)
		{
			this.working = true;
			this.SetButtons();
			this.text.Text = Txt.T("Working\u2026");
			new Thread(delegate()
			{
				string r;
				try { r = make(); } catch (Exception ex) { r = Txt.F("This didn't work: {0}", ex.Message); }
				try { base.BeginInvoke(new Action(delegate() { this.working = false; this.text.Text = r.Replace("\r\n", "\n").Replace("\n", Environment.NewLine); this.SetButtons(); })); }
				catch (InvalidOperationException) { /* the window was closed */ }
			}) { IsBackground = true }.Start();
		}

		private void ShowReport()
		{
			if (this.working || this.list.SelectedItems.Count != 1) { return; }
			string path = (string)this.list.SelectedItems[0].Tag;
			this.Work(delegate() { return SessionText.Report(Session.Load(path, false)); });
		}

		private void Compare()
		{
			string a = (string)this.list.SelectedItems[0].Tag, b = (string)this.list.SelectedItems[1].Tag;
			this.Work(delegate() { return SessionDiff.Of(Session.Load(a, false), Session.Load(b, false)).Text(); });
		}

		private void StartReplay()
		{
			try { this.Replay = this.Picked(0); }
			catch (Exception ex) { MessageBox.Show(this, ex.Message, this.Text); return; }
			base.Close();
		}

		private void Share()
		{
			string path = (string)this.list.SelectedItems[0].Tag;
			using (SaveFileDialog d = new SaveFileDialog { Filter = "Session (*" + Session.Extension + ")|*" + Session.Extension, FileName = Path.GetFileNameWithoutExtension(path) + "-without-vin" + Session.Extension, Title = Txt.T("Copy without VIN") })
			{
				if (d.ShowDialog(this) != DialogResult.OK) { return; }
				if (string.Equals(Path.GetFullPath(d.FileName), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(this, Txt.T("Give the copy another name, or the original is lost."), this.Text); return; }
				string to = d.FileName;
				this.Work(delegate()
				{
					Session s = Session.Load(path, false);
					s.WithoutVin().Save(to);
					return Txt.F("Saved: {0}\n\nHidden: the last eight characters of every VIN found, serial numbers in record F18C, and exchanges a PIN could be worked out from.\nStill in it: the model, part numbers, fault codes, settings, mileage if it was read, dates, and serial numbers older units keep elsewhere.{1} Look through it before you put it online.", to, s.Vin.Length == 17 ? "" : Txt.T("\n\nCAREFUL: the VIN was not read in this session. Pieces of it can still be in there, because the program doesn't know what to look for."));
				});
			}
		}

		private void OpenFile()
		{
			using (OpenFileDialog d = new OpenFileDialog { Filter = "Session (*" + Session.Extension + ")|*" + Session.Extension + "|All files|*.*" })
			{
				if (d.ShowDialog(this) != DialogResult.OK) { return; }
				try { Session.Load(d.FileName, true); }
				catch (Exception ex) { MessageBox.Show(this, ex.Message, this.Text); return; }
				this.added.Add(d.FileName);
				this.Fill();
				foreach (ListViewItem it in this.list.Items) { it.Selected = (string)it.Tag == d.FileName; }
			}
		}

		private void OpenFolder()
		{
			try { Directory.CreateDirectory(Session.Folder); } catch (IOException) { }
			Plat.OpenUrl(Session.Folder);
		}

		private void SaveText()
		{
			try
			{
				string dir = Path.Combine(Plat.DataDir, "reports");
				Directory.CreateDirectory(dir);
				string file = Path.Combine(dir, "session-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
				File.WriteAllText(file, this.text.Text, new UTF8Encoding(true));
				MessageBox.Show(this, Txt.F("Saved:\n{0}", file), this.Text);
			}
			catch (Exception ex) { MessageBox.Show(this, Txt.F("Could not save: {0}", ex.Message), this.Text); }
		}
	}
}
