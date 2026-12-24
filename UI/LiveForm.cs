// Shared frame of the windows that keep reading one module: tabs, start/stop, status line, saving.
// While it is open nothing else may use the cable (the main window sees to that). GPL-3.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ZoneTool
{
	internal abstract class LiveForm : Form
	{
		protected readonly bool IsDemo;
		protected readonly Action<string> Log;
		protected readonly Panel[] Pages;
		protected readonly Font Bold = new Font(Plat.UiFont, 9f, FontStyle.Bold);
		protected readonly Font Big = new Font(Plat.UiFont, 11f, FontStyle.Bold);

		private readonly Button[] tabs;
		private readonly Label status;
		private readonly Button run;
		private readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 100 };
		private ILiveReader reader;
		private bool closeWhenEnded;
		private DateTime rateFrom;
		private int rateCount;
		private string rate = "";
		private bool slow;
		private bool answered;

		protected LiveForm(string title, string[] pageNames, bool isDemo, Action<string> log)
		{
			this.IsDemo = isDemo;
			this.Log = log;
			this.Text = title + (isDemo ? Txt.T("  \u2014  DEMO, invented values") : "");
			base.ClientSize = new Size(1000, 660);
			base.FormBorderStyle = FormBorderStyle.FixedDialog;
			base.MaximizeBox = false;
			base.MinimizeBox = false;
			base.ShowInTaskbar = false;
			base.StartPosition = FormStartPosition.CenterParent;
			this.Font = new Font(Plat.UiFont, 9f);
			this.BackColor = Theme.Bg;
			this.ForeColor = Theme.Text;

			this.run = this.Btn(Txt.T("Stop"), 12, 10, 90, Theme.Blue, Color.White);
			this.run.Click += delegate(object s, EventArgs e) { if (this.reader == null) { this.StartReading(); } else { this.reader.Stop(); } };
			this.status = this.Lbl("", 114, 16, isDemo ? 330 : 870, Theme.Cyan);
			base.Controls.Add(this.run);
			base.Controls.Add(this.status);

			this.tabs = new Button[pageNames.Length];
			this.Pages = new Panel[pageNames.Length];
			for (int i = 0; i < pageNames.Length; i++)
			{
				int n = i;
				this.tabs[i] = this.Btn(pageNames[i], 12 + i * 174, 48, 168, Theme.Card, Theme.Text);
				this.tabs[i].Click += delegate(object s, EventArgs e) { this.ShowPage(n); };
				this.Pages[i] = new Panel { Left = 12, Top = 84, Width = 976, Height = 564, BackColor = Theme.Panel, Visible = false };
				base.Controls.Add(this.tabs[i]);
				base.Controls.Add(this.Pages[i]);
			}
			this.ShowPage(0);

			this.tick.Tick += delegate(object s, EventArgs e) { this.OnTick(); };
			base.Shown += delegate(object s, EventArgs e) { Theme.Fit(this); this.StartReading(); this.tick.Start(); };
			base.FormClosing += delegate(object s, FormClosingEventArgs e)
			{
				// Let the reader close its session before the cable is given back.
				if (this.reader != null)
				{
					e.Cancel = true;
					this.closeWhenEnded = true;
					this.reader.Stop();
				}
			};
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				this.tick.Dispose();
				this.Bold.Dispose();
				this.Big.Dispose();
			}
			base.Dispose(disposing);
		}

		// ---------------- for the windows ----------------

		// A fresh reader; called each time reading starts.
		protected abstract ILiveReader NewReader();

		// Collects the new samples and shows them. Returns how many there were.
		protected abstract int Collect();

		// Reading ended, by itself or not. Collect() has already had the last samples.
		protected virtual void OnEnded() { }

		// Text for the status line while the reader has nothing to read again and again; "" = show the rate.
		protected virtual string Idle { get { return ""; } }

		protected bool Reading { get { return this.reader != null; } }

		public void ShowPage(int n)
		{
			for (int i = 0; i < this.Pages.Length; i++)
			{
				this.Pages[i].Visible = i == n;
				this.tabs[i].BackColor = (i == n) ? Theme.Blue : Theme.Card;
				this.tabs[i].ForeColor = (i == n) ? Color.White : Theme.Text;
			}
		}

		protected Button Btn(string text, int x, int y, int w, Color back, Color fore)
		{
			Button b = new Button { Text = text, Left = x, Top = y, Width = w, Height = 28, FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = fore, Font = this.Bold, Cursor = Cursors.Hand };
			b.FlatAppearance.BorderSize = 0;
			// A blue button that can't be pressed looks as if it can.
			if (back == Theme.Blue) { b.EnabledChanged += delegate(object s, EventArgs e) { b.BackColor = b.Enabled ? back : Theme.Card; }; }
			return b;
		}

		// Buttons that act on the invented car, at the top right of the window.
		protected void AddDemoButtons(string[] texts, Action<int> press)
		{
			int w = 540 / texts.Length;
			for (int i = 0; i < texts.Length; i++)
			{
				int n = i;
				Button b = this.Btn(texts[i], 452 + i * w, 10, w - 6, Theme.Amber, Color.Black);
				b.Click += delegate(object s, EventArgs e) { press(n); };
				base.Controls.Add(b);
			}
		}

		protected Label Lbl(string text, int x, int y, int w, Color fore)
		{
			return new Label { Text = text, Left = x, Top = y, Width = w, Height = 18, ForeColor = fore, BackColor = Color.Transparent, AutoEllipsis = true };
		}

		protected Label Head(Panel p, string text, int x, int y, int w)
		{
			Label l = this.Lbl(text, x, y, w, Theme.Cyan);
			l.Font = this.Bold;
			p.Controls.Add(l);
			return l;
		}

		protected Label Cell(Panel p, int x, int y, int w, int h)
		{
			Label c = new Label { Left = x, Top = y, Width = w, Height = h, TextAlign = ContentAlignment.MiddleCenter, BackColor = Theme.Input, ForeColor = Theme.Sub, Text = "-", AutoEllipsis = true };
			p.Controls.Add(c);
			return c;
		}

		protected static void ShowCell(Label c, string text, bool on)
		{
			c.Text = text;
			c.BackColor = on ? Theme.Green : Theme.Input;
			c.ForeColor = on ? Color.Black : Theme.Text;
		}

		protected TextBox Box(Panel p, int x, int y, int w, int h)
		{
			TextBox t = new TextBox { Left = x, Top = y, Width = w, Height = h, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Input, ForeColor = Theme.Text, Font = Theme.Mono(9f) };
			p.Controls.Add(t);
			return t;
		}

		protected void HelpPage(Panel p, string text)
		{
			TextBox help = this.Box(p, 10, 10, 956, 544);
			help.Font = new Font(Plat.UiFont, 9.5f);
			help.Text = text.Replace("\n", Environment.NewLine);
		}

		// Adds lines to a box without letting it grow for ever.
		protected static void AddLines(TextBox box, string lines)
		{
			if (lines.Length == 0) { return; }
			if (box.TextLength > 60000) { box.Clear(); }
			box.AppendText(lines);
		}

		protected static void Keep<T>(List<T> all, T sample)
		{
			if (all.Count >= LiveReader<T>.KeepSamples) { all.RemoveRange(0, LiveReader<T>.KeepSamples / 10); }
			all.Add(sample);
		}

		protected void SaveText(string folder, string name, string ext, string text)
		{
			try
			{
				string dir = Path.Combine(Plat.DataDir, folder);
				Directory.CreateDirectory(dir);
				string file = Path.Combine(dir, name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + (this.IsDemo ? "-demo" : "") + ext);
				File.WriteAllText(file, text, new UTF8Encoding(true));
				this.Log(Txt.F("Saved {0}", file));
				MessageBox.Show(this, Txt.F("Saved:\n{0}", file), this.Text);
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, Txt.F("Could not save: {0}", ex.Message), this.Text);
			}
		}

		// ---------------- reading ----------------

		private void StartReading()
		{
			if (this.reader != null || this.closeWhenEnded) { return; }
			this.rateFrom = DateTime.Now;
			this.rateCount = 0;
			this.rate = "";
			this.slow = false;
			this.answered = false;
			this.reader = this.NewReader();
			this.run.Text = Txt.T("Stop");
			this.SetStatus(Txt.T("Connecting\u2026"), Theme.Cyan);
			new Thread(this.reader.Run) { IsBackground = true, Name = "live" }.Start();
		}

		private void OnTick()
		{
			if (this.reader == null) { return; }
			bool ended = this.reader.Ended;
			int n = this.Collect();
			this.rateCount += n;
			this.answered |= n > 0;
			double sec = (DateTime.Now - this.rateFrom).TotalSeconds;
			if (sec >= 2)
			{
				this.rate = (this.rateCount == 0) ? Txt.T("no answers right now") : (Txt.F("{0} readings a second", (this.rateCount / sec).ToString("0")));
				this.slow = this.rateCount == 0;
				this.rateFrom = DateTime.Now;
				this.rateCount = 0;
			}
			if (!ended && this.Idle.Length > 0) { this.SetStatus(this.Idle, Theme.Cyan); }
			else if (!ended && this.answered) { this.SetStatus(Txt.F("Reading. {0}", this.rate), this.slow ? Theme.Amber : Theme.Green); }
			if (!ended) { return; }
			string why = this.reader.Reason;
			this.reader = null;
			this.run.Text = Txt.T("Start");
			this.SetStatus((why.Length > 0) ? why : Txt.T("Stopped."), (why.Length > 0) ? Theme.Amber : Theme.Sub);
			if (why.Length > 0) { this.Log(why); }
			this.OnEnded();
			if (this.closeWhenEnded) { base.Close(); }
		}

		private void SetStatus(string s, Color c)
		{
			this.status.ForeColor = c;
			this.status.Text = s;
		}
	}
}
