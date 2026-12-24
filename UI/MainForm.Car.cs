// The car in the main window: finding out which one it is, picking another, and the windows that work for
// every car (full scan, codes and values, live graphs, sessions). GPL-3.0.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ZoneTool
{
	internal partial class MainForm
	{
		private Button btnFull;

		private LinkLabel lblCar;

		private ToolStripMenuItem menuFull, menuGraphs, menuCodes, menuSessions, menuCar, menuLang, menuAbout;

		// What the car said about itself; null when nothing was asked yet.
		private CarIdentity identity;

		// How the car in the window was chosen. Stays after disconnecting.
		private string carHow = "", carHowSure = "";

		private const string Picked = "picked by hand", LastTime = "used last time", Recognised = "recognised: {0}", Recording = "from the recording";

		// how: English, translated when shown.
		private void How(string how, string sure) { this.carHow = how; this.carHowSure = sure; }

		private void AddCarMenu()
		{
			this.menuFull = this.CarItem(delegate() { this.ShowCodes(true); });
			this.menuGraphs = this.CarItem(this.ShowGraphs);
			this.menuCodes = this.CarItem(delegate() { this.ShowCodes(false); });
			this.menuSessions = this.CarItem(this.ShowSessions);
			this.menuCar = this.CarItem(this.PickCar);
			this.menuTools.DropDownItems.Add(new ToolStripSeparator());
			this.menuLang = new ToolStripMenuItem();
			this.menuLang.Click += delegate(object s, EventArgs e) { this.AddLanguage(); };
			this.menuAbout = new ToolStripMenuItem();
			this.menuAbout.Click += delegate(object s, EventArgs e) { this.ShowAbout(); };
		}

		private ToolStripMenuItem CarItem(Action open)
		{
			ToolStripMenuItem m = new ToolStripMenuItem();
			m.Click += delegate(object s, EventArgs e) { open(); };
			this.menuTools.DropDownItems.Add(m);
			return m;
		}

		private void ShowCarTexts()
		{
			this.btnFull.Text = Txt.T("Full scan");
			this.menuFull.Text = Txt.T("Full scan of the car\u2026");
			this.menuGraphs.Text = Txt.T("Live values and graphs\u2026");
			this.menuCodes.Text = Txt.T("All fault codes and values\u2026");
			this.menuSessions.Text = Txt.T("Sessions: replay, compare, share\u2026");
			this.menuCar.Text = Txt.T("Which car is this?\u2026");
			this.menuLang.Text = Txt.T("Add a language\u2026");
			this.menuAbout.Text = Txt.F("About {0}\u2026", AppInfo.Name);
			string sure = (this.carHow.Length == 0) ? "" : " [" + Txt.F(this.carHow, Txt.T(this.carHowSure)) + "]";
			string change = Txt.T("Change\u2026");
			this.lblCar.Text = Txt.F("Car: {0}{1}   {2}", Cars.Current.Title, Cars.Current.Any ? "" : sure, change);
			this.lblCar.LinkArea = new LinkArea(this.lblCar.Text.Length - change.Length, change.Length);
			this.Text = AppInfo.Name + ((this.trans is DemoTransport) ? Txt.T("  \u2014  DEMO") : (this.trans is ReplayTransport) ? Txt.T("  \u2014  REPLAY") : "") + ((this.vin.Length > 0) ? Txt.F("  \u2014  VIN {0}", this.vin) : "");
		}

		// Runs on the worker thread, before the ECU list is probed.
		private void Recognise(ITransport tr)
		{
			this.identity = null;
			CarIdentity id;
			try { id = CarRecognizer.Read(tr); }
			catch (Exception ex) { this.L(Txt.F("Which car: {0}", ex.Message)); return; }
			this.identity = id;
			this.vin = id.Vin;
			this.kwpBsi = id.Uds == false;
			if (id.Vin.Length > 0)
			{
				string maker = CarRecognizer.Maker(id.Vin);
				this.L("VIN: " + id.Vin + ((maker.Length > 0) ? "  (" + Txt.T(maker) + ")" : ""));
				Recorder.Note("vin", id.Vin);
			}
			this.L(id.Text());
			CarPack best = (id.Best == null) ? null : id.Best.Pack;
			// Several fit equally well: don't guess. The one that was picked before stays.
			if (id.Tie) { best = null; }
			if (best == null)
			{
				if (Cars.Current.Any) { this.L(Txt.T("Every unit can still be read. Pick your car in Tools > Which car is this? for a shorter list.")); }
				else { this.L(Txt.F("Using the car that was picked before: {0}. Not yours? Tools > Which car is this?", Cars.Current.Title)); }
				best = Cars.Current;
				if (this.carHow != Picked) { this.How(LastTime, ""); }
			}
			else { this.How(Recognised, id.Certainty); }
			this.UseCar(best, id.Uds);
		}

		private void UseCar(CarPack p, bool? uds)
		{
			p.UseElectronics(uds);
			Cars.Current = p;
			Data.Modules = MainList.For(Data.Modules, p);
			Cfg.Car = p.Code;
			Recorder.Note("car", p.Code + "|" + p.Name);
			this.L(Txt.F("Car pack: {0}, {1} kinds of control unit. Source: {2}", p.Title, p.Modules.Count, p.Source));
		}

		// The invented car says who it is too, so recognising can be tried.
		private void DemoSession()
		{
			Recorder.Start(Session.Folder, "Demo", true);
			this.Recognise(new DemoCar(Cars.Current));
			this.ShowCarTexts();
		}

		private void EndSession()
		{
			string path = Recorder.CurrentPath;
			Recorder.Stop();
			if (Recorder.Problem.Length > 0) { this.L(Recorder.Problem); }
			else if (path.Length > 0) { this.L(Txt.F("Session saved: {0}  (Tools > Sessions)", path)); }
			this.vin = "";
			this.identity = null;
			this.ShowCarTexts();
		}

		private void PickCar()
		{
			if (this.busy) { return; }
			using (CarForm f = new CarForm(this.identity))
			{
				if (f.ShowDialog(this) != DialogResult.OK || f.Picked == null) { return; }
				this.How(Picked, "");
				this.UseCar(f.Picked, (this.identity == null) ? null : this.identity.Uds);
				Cfg.Save();
				if (this.trans is DemoTransport)
				{
					this.EndSession();
					this.DemoSession();
				}
				this.PopulateModules(Data.Modules);
				this.ShowCarTexts();
				if (this.trans != null && this.trans.IsOpen && !(this.trans is DemoTransport)) { this.L(Txt.T("The ECU list now shows every unit this car can have, not only the ones that answered. Full scan asks them all.")); }
			}
		}

		// ---------------- windows ----------------

		private void ShowCodes(bool scan)
		{
			CarModule first = Cars.Current.OfMain(this.curMod);
			this.WithCable(delegate(ITransport t)
			{
				using (CodesForm f = new CodesForm(t, t is DemoTransport, scan ? null : first, scan, this.identity, this.L)) { f.ShowDialog(this); }
			});
		}

		private void ShowGraphs()
		{
			this.WithCable(delegate(ITransport t)
			{
				using (GraphForm f = new GraphForm(t, t is DemoTransport, this.L)) { f.ShowDialog(this); }
			});
		}

		// Works without a car.
		private void ShowSessions()
		{
			if (this.busy) { return; }
			Session replay;
			using (SessionsForm f = new SessionsForm(this.L))
			{
				f.ShowDialog(this);
				replay = f.Replay;
			}
			if (replay != null) { this.StartReplay(replay); }
		}

		private void StartReplay(Session s)
		{
			if (this.trans != null && this.trans.IsOpen)
			{
				this.trans.Close();
				this.trans = null;
				this.EndSession();
			}
			ReplayTransport r = new ReplayTransport(s, false) { Log = new Action<string>(this.L) };
			r.Open(null);
			this.trans = r;
			CarPack p = Cars.Find(s.CarCode);
			if (p != null) { this.How(Recording, ""); this.UseCar(p, null); }
			this.lblStatus.Text = Txt.F("Connected {0}", this.ConnTarget());
			this.lblStatus.ForeColor = Theme.Amber;
			this.btnConn.Text = Txt.T("Disconnect");
			this.L(Txt.F("Replaying {0}, {1} questions and answers. Questions that weren't asked then stay unanswered.", s.Title, s.Items.Count));
			this.DetectEcus();
		}

		private void ShowAbout()
		{
			MessageBox.Show(this,
				Txt.F("{0} {1}\n{2}\n{3}\n\nFree software under the GNU General Public License, version 3. No warranty.\n\nCar data: PSA-RE by prototux and others, Apache License 2.0\nhttps://github.com/prototux/PSA-RE\n\n{4} cars, {5} kinds of control unit, {6} part numbers.\n\nNot made or approved by Stellantis. Only the Peugeot 1007 was tried on a real car.", AppInfo.Name, AppInfo.Version, AppInfo.BasedOn, AppInfo.Upstream, Cars.All.FindAll(delegate(CarPack p) { return !p.Any; }).Count, Ecus.All.Count, Ecus.PartCount),
				Txt.F("About {0}", AppInfo.Name), MessageBoxButtons.OK, MessageBoxIcon.Information);
		}
	}
}
