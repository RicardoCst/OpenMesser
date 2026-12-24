// "Which car is this?": what the program found out, and a list to pick another car from. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace ZoneTool
{
	internal class CarForm : Form
	{
		private readonly TextBox filter;
		private readonly ListView list;
		private readonly CarIdentity id;
		private readonly Label about;

		public CarPack Picked;

		public CarForm(CarIdentity id)
		{
			this.id = id;
			this.Text = Txt.T("Which car is this?");
			base.ClientSize = new Size(760, 560);
			base.FormBorderStyle = FormBorderStyle.FixedDialog;
			base.MaximizeBox = false;
			base.MinimizeBox = false;
			base.ShowInTaskbar = false;
			base.StartPosition = FormStartPosition.CenterParent;
			this.Font = new Font(Plat.UiFont, 9f);
			base.Load += delegate(object s, EventArgs e) { Theme.Fit(this); };
			this.BackColor = Theme.Bg;
			this.ForeColor = Theme.Text;
			Label found = new Label { Left = 12, Top = 12, Width = 736, Height = 54, ForeColor = Theme.Text, Text = (id == null) ? Txt.T("Connect first and the program finds out by itself. Or pick the car here: for a car that can't be recognised, or to look codes up without one.") : id.Text() };
			base.Controls.Add(found);
			base.Controls.Add(new Label { Left = 12, Top = 75, Width = 60, Height = 18, Text = Txt.T("Search:"), ForeColor = Theme.Sub });
			this.filter = new TextBox { Left = 74, Top = 72, Width = 300, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Input, ForeColor = Theme.Text };
			this.filter.TextChanged += delegate(object s, EventArgs e) { this.Fill(); };
			base.Controls.Add(this.filter);
			this.list = new ListView
			{
				Left = 12, Top = 102, Width = 736, Height = 356, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, BorderStyle = BorderStyle.FixedSingle,
				BackColor = Theme.Input, ForeColor = Theme.Text, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true
			};
			this.list.Columns.Add(Txt.T("Car"), 300);
			this.list.Columns.Add(Txt.T("Years"), 90);
			this.list.Columns.Add(Txt.T("PSA code"), 74);
			this.list.Columns.Add(Txt.T("Fits the connected car"), 248);
			this.list.SelectedIndexChanged += delegate(object s, EventArgs e) { this.ShowAbout(); };
			Theme.DarkList(this.list, delegate(ListViewItem it, int c) { return it.SubItems[3].Text.Length > 0 && it.SubItems[3].Text != Txt.T("less likely"); });
			this.list.DoubleClick += delegate(object s, EventArgs e) { this.Take(); };
			base.Controls.Add(this.list);
			this.about = new Label { Left = 12, Top = 466, Width = 736, Height = 48, ForeColor = Theme.Sub };
			base.Controls.Add(this.about);
			Button ok = Make(Txt.T("Use this car"), 520, Theme.Blue, Color.White), no = Make(Txt.T("Cancel"), 638, Theme.Card, Theme.Text);
			ok.Click += delegate(object s, EventArgs e) { this.Take(); };
			no.DialogResult = DialogResult.Cancel;
			base.Controls.Add(ok);
			base.Controls.Add(no);
			base.AcceptButton = ok;
			base.CancelButton = no;
			this.Fill();
		}

		private static Button Make(string text, int x, Color back, Color fore)
		{
			Button b = new Button { Text = text, Left = x, Top = 522, Width = 110, Height = 28, FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = fore };
			b.FlatAppearance.BorderSize = 0;
			return b;
		}

		private void Fill()
		{
			string[] words = this.filter.Text.ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			List<CarPack> l = new List<CarPack>();
			// The ones that fit come first.
			if (this.id != null) { foreach (CarGuess g in this.id.Guesses) { l.Add(g.Pack); } }
			foreach (CarPack p in Cars.All) { if (p.Any) { l.Insert((this.id == null) ? 0 : this.id.Guesses.Count, p); } else if (!l.Contains(p)) { l.Add(p); } }
			this.list.BeginUpdate();
			this.list.Items.Clear();
			foreach (CarPack p in l)
			{
				string hay = (string.Join(" ", p.Names.ToArray()) + " " + p.Code + " " + p.Years).ToLowerInvariant();
				if (Array.Exists(words, delegate(string w) { return hay.IndexOf(w, StringComparison.Ordinal) < 0; })) { continue; }
				CarGuess g = (this.id == null) ? null : this.id.Guesses.Find(delegate(CarGuess x) { return x.Pack == p; });
				ListViewItem it = new ListViewItem(new string[] { p.Name, p.Years, p.Code, (g == null) ? "" : (g == this.id.Best && !this.id.Tie) ? Txt.T(this.id.Certainty) : (g.Score == this.id.Best.Score) ? Txt.T("possible") : Txt.T("less likely") }) { Tag = p, ToolTipText = string.Join("\n", p.Names.ToArray()) };
				this.list.Items.Add(it);
				if (p == Cars.Current) { it.Selected = true; }
			}
			this.list.EndUpdate();
			if (this.list.SelectedItems.Count == 0 && this.list.Items.Count > 0) { this.list.Items[0].Selected = true; }
			if (this.list.SelectedItems.Count > 0) { this.list.SelectedItems[0].EnsureVisible(); }
			this.ShowAbout();
		}

		private void ShowAbout()
		{
			if (this.list.SelectedItems.Count == 0) { this.about.Text = Txt.T("No car found with these words."); return; }
			CarPack p = (CarPack)this.list.SelectedItems[0].Tag;
			if (p.Any) { this.about.Text = Txt.T("Asks every known address and names a unit when its part number is known. Use this when your car isn't in the list."); return; }
			string also = string.Join(", ", p.Names.GetRange(1, Math.Min(5, p.Names.Count - 1)).ToArray());
			this.about.Text = Txt.F("{0} kinds of control unit known. {1}Data: {2}", p.Modules.Count, (also.Length > 0) ? Txt.F("Also: {0}. ", also) : "", p.Source);
		}

		private void Take()
		{
			if (this.list.SelectedItems.Count == 0) { return; }
			this.Picked = (CarPack)this.list.SelectedItems[0].Tag;
			base.DialogResult = DialogResult.OK;
		}
	}
}
