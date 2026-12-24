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

		private ToolStripMenuItem menuFull, menuGraphs, menuCodes, menuSessions, menuCar, menuAbout;

		// What the car said about itself; null when nothing was asked yet.
		private CarIdentity identity;

		// How the car in the window was chosen. Stays after disconnecting.
		private string carHow = "", carHowFi = "";

		private const string Picked = "picked by hand";

		private void How(string en, string fi) { this.carHow = en; this.carHowFi = fi; }

		private void AddCarMenu()
		{
			this.menuFull = this.CarItem(delegate() { this.ShowCodes(true); });
			this.menuGraphs = this.CarItem(this.ShowGraphs);
			this.menuCodes = this.CarItem(delegate() { this.ShowCodes(false); });
			this.menuSessions = this.CarItem(this.ShowSessions);
			this.menuCar = this.CarItem(this.PickCar);
			this.menuTools.DropDownItems.Add(new ToolStripSeparator());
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
			bool fi = this.lang == "fi";
			this.btnFull.Text = fi ? "Koko auto" : "Full scan";
			this.menuFull.Text = fi ? "Koko auton tarkistus\u2026" : "Full scan of the car\u2026";
			this.menuGraphs.Text = fi ? "Mittausarvot ja k\u00e4yr\u00e4t\u2026" : "Live values and graphs\u2026";
			this.menuCodes.Text = fi ? "Kaikki vikakoodit ja arvot\u2026" : "All fault codes and values\u2026";
			this.menuSessions.Text = fi ? "Tallenteet: toista, vertaa, jaa\u2026" : "Sessions: replay, compare, share\u2026";
			this.menuCar.Text = fi ? "Mik\u00e4 auto t\u00e4m\u00e4 on?\u2026" : "Which car is this?\u2026";
			this.menuAbout.Text = (fi ? "Tietoja: " : "About ") + AppInfo.Name + "\u2026";
			string sure = (this.carHow.Length == 0) ? "" : " [" + (fi ? this.carHowFi : this.carHow) + "]";
			this.lblCar.Text = (fi ? "Auto: " : "Car: ") + Cars.Current.Title + (Cars.Current.Any ? "" : sure) + (fi ? "   Vaihda\u2026" : "   Change\u2026");
			int at = this.lblCar.Text.Length - (fi ? 7 : 7);
			this.lblCar.LinkArea = new LinkArea(at, 7);
			this.Text = AppInfo.Name + ((this.trans is DemoTransport) ? "  \u2014  DEMO" : (this.trans is ReplayTransport) ? "  \u2014  REPLAY" : "") + ((this.vin.Length > 0) ? "  \u2014  VIN " + this.vin : "");
		}

		// Runs on the worker thread, before the ECU list is probed.
		private void Recognise(ITransport tr)
		{
			this.identity = null;
			CarIdentity id;
			try { id = CarRecognizer.Read(tr); }
			catch (Exception ex) { this.L("Which car: " + ex.Message); return; }
			this.identity = id;
			this.vin = id.Vin;
			this.kwpBsi = id.Uds == false;
			if (id.Vin.Length > 0)
			{
				string maker = CarRecognizer.Maker(id.Vin);
				this.L("VIN: " + id.Vin + ((maker.Length > 0) ? "  (" + maker + ")" : ""));
				Recorder.Note("vin", id.Vin);
			}
			this.L(id.Text());
			CarPack best = (id.Best == null) ? null : id.Best.Pack;
			// Several fit equally well: don't guess. The one that was picked before stays.
			if (id.Tie) { best = null; }
			if (best == null)
			{
				if (Cars.Current.Any) { this.L("Every unit can still be read. Pick your car in Tools > Which car is this? for a shorter list."); }
				else { this.L("Using the car that was picked before: " + Cars.Current.Title + ". Not yours? Tools > Which car is this?"); }
				best = Cars.Current;
				if (this.carHow != Picked) { this.How("used last time", "viimeksi k\u00e4ytetty"); }
			}
			else { this.How("recognised: " + id.Certainty, "tunnistettu"); }
			this.UseCar(best, id.Uds);
		}

		private void UseCar(CarPack p, bool? uds)
		{
			p.UseElectronics(uds);
			Cars.Current = p;
			Data.Modules = MainList.For(Data.Modules, p);
			Cfg.Car = p.Code;
			Recorder.Note("car", p.Code + "|" + p.Name);
			this.L("Car pack: " + p.Title + ", " + p.Modules.Count + " kinds of control unit. Source: " + p.Source);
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
			else if (path.Length > 0) { this.L("Session saved: " + path + "  (Tools > Sessions)"); }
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
				this.How(Picked, "valittu");
				this.UseCar(f.Picked, (this.identity == null) ? null : this.identity.Uds);
				Cfg.Save();
				if (this.trans is DemoTransport)
				{
					this.EndSession();
					this.DemoSession();
				}
				this.PopulateModules(Data.Modules);
				this.ShowCarTexts();
				if (this.trans != null && this.trans.IsOpen && !(this.trans is DemoTransport)) { this.L("The ECU list now shows every unit this car can have, not only the ones that answered. Full scan asks them all."); }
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
			if (p != null) { this.How("from the recording", "tallenteesta"); this.UseCar(p, null); }
			this.lblStatus.Text = this.T("connto") + this.ConnTarget();
			this.lblStatus.ForeColor = Theme.Amber;
			this.btnConn.Text = this.T("disc");
			this.L("Replaying " + s.Title + ", " + s.Items.Count + " questions and answers. Questions that weren't asked then stay unanswered.");
			this.DetectEcus();
		}

		private void ShowAbout()
		{
			MessageBox.Show(this,
				AppInfo.Name + " " + AppInfo.Version + "\n" + AppInfo.BasedOn + "\n" + AppInfo.Upstream + "\n\n"
				+ "Free software under the GNU General Public License, version 3. No warranty.\n\n"
				+ "Car data: PSA-RE by prototux and others, Apache License 2.0\nhttps://github.com/prototux/PSA-RE\n\n"
				+ Cars.All.FindAll(delegate(CarPack p) { return !p.Any; }).Count + " cars, " + Ecus.All.Count + " kinds of control unit, " + Ecus.PartCount + " part numbers.\n\n"
				+ "Not made or approved by Stellantis. Only the Peugeot 1007 was tried on a real car.",
				"About " + AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
		}
	}
}
