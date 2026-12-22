// Hooks the sliding door and central locking windows into the main window. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ZoneTool
{
	internal partial class MainForm
	{
		private const string DoorModuleId = "MDPLC_2004";

		private ToolStripMenuItem menuDoors;

		private ToolStripMenuItem menuLocks;

		private void ShowDoors()
		{
			Module mod = Data.Modules.Find(delegate(Module m) { return m.Id == DoorModuleId; });
			if (mod == null) { MessageBox.Show("zones.json: " + DoorModuleId + "?"); return; }
			this.WithCable(delegate(ITransport t)
			{
				using (DoorForm f = new DoorForm(t, mod, t is DemoTransport, this.L))
				{
					f.ShowDialog(this);
					if (f.LearnedPart != null)
					{
						Cfg.DoorShut = DoorMemory.Store(f.LearnedPart, f.LearnedShutIsActive);
						Cfg.Save();
					}
				}
			});
		}

		private void ShowLocks()
		{
			if (Data.MappedParams.Count == 0) { MessageBox.Show("bsi-mapped-params.json is missing. Unzip the whole package again."); return; }
			this.WithCable(delegate(ITransport t)
			{
				using (LockForm f = new LockForm(t, t is DemoTransport, this.L)) { f.ShowDialog(this); }
			});
		}

		// These windows read all the time: nothing else may use the cable, and logging every command
		// would flood the log. They log changes themselves.
		private void WithCable(Action<ITransport> show)
		{
			if (this.busy) { return; }
			if (this.trans == null || !this.trans.IsOpen)
			{
				MessageBox.Show((this.lang == "fi") ? "Ei yhteytt\u00e4." : "Not connected. Pick J2534 (or Demo to try it without a car) and press Connect first.");
				return;
			}
			this.busy = true;
			this.SetButtons(false);
			ITransport t = this.trans;
			t.Log = delegate(string s) { };
			try
			{
				show(t);
			}
			finally
			{
				t.Log = new Action<string>(this.L);
				this.busy = false;
				this.SetButtons(true);
			}
		}

		// After a normal Read of the door module: log what it is, and show the learned meaning of its lock contact.
		private void DoorsAfterRead(Module mod, List<ZoneView> read)
		{
			if (mod.Id != DoorModuleId) { return; }
			ZoneView z80 = read.Find(delegate(ZoneView v) { return v.Zone.Id == "80"; });
			DoorIdent id = (z80 == null || this.trans is DemoTransport) ? null : DoorIdent.Parse(z80.OrigHex);
			DoorMemory.Label(mod, (id == null) ? null : DoorMemory.ShutIsActive(Cfg.DoorShut, id.Ref));
			if (id != null)
			{
				this.L("MDPLC: " + id.Short());
				this.L("MDPLC: " + id.Trust());
			}
		}

		// Row above the settings of the door module or the 2004-era BSI that opens its window.
		private void AddDoorRow()
		{
			if (this.curMod == null) { return; }
			bool fi = this.lang == "fi";
			if (this.curMod.Id == DoorModuleId)
			{
				this.AddWindowRow(fi ? "Liukuovet: live ja testi\u2026" : "Live door view and door test\u2026",
					"Watch the doors move, learn which lock contact state means shut, identify the module. Only reads.", this.ShowDoors);
			}
			else if (this.curMod.Id == "BSI2004")
			{
				this.AddWindowRow(fi ? "Keskuslukitus: live ja testi\u2026" : "Live locking view and test\u2026",
					"Car relocks itself? See what the BSI orders and what each lock reports back. Only reads.", this.ShowLocks);
			}
		}

		private void AddWindowRow(string button, string text, Action open)
		{
			Panel row = this.NewRow();
			Button b = new Button
			{
				Left = 8, Top = 4, Width = 250, Height = 26, FlatStyle = FlatStyle.Flat, BackColor = Theme.Blue, ForeColor = Color.White,
				Font = MainForm.HeaderFont, Cursor = Cursors.Hand, Text = button
			};
			b.FlatAppearance.BorderSize = 0;
			b.Click += delegate(object s, EventArgs e) { open(); };
			row.Controls.Add(b);
			row.Controls.Add(new Label { Left = 270, Top = 9, Width = 760, ForeColor = Theme.Sub, AutoEllipsis = true, Text = text });
			this.pnlFields.Controls.Add(row);
		}
	}
}
