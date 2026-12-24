// Stellantis Config Messer - split out of the original single ZoneTool.cs (GPL-3.0).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
namespace ZoneTool
{
	internal partial class MainForm : Form
	{
		// Transport list: index 0 = Arduino (serial, arduino-psa-diag), 1 = Demo (no hardware),
		// 2 = J2534 PassThru adapter (read-only, see J2534Transport.cs).
		private bool J2534Sel()
		{
			return this.cbTrans.SelectedIndex == 2;
		}

		// Writes need the ECU's unlock key; without one Sk.Key() would throw half-way through a write.
		private bool NoUnlockKey()
		{
			if (this.curMod != null && string.IsNullOrEmpty(this.curMod.Key))
			{
				MessageBox.Show(Txt.T("There is no unlock key for this ECU, so writing is not possible. Reading still works."), Txt.T("No unlock key"), MessageBoxButtons.OK, MessageBoxIcon.Information);
				return true;
			}
			return false;
		}

		// J2534 is read-only in this build. Called at the start of every action that writes to a car.
		private bool BlockedReadOnly()
		{
			if (this.trans is ReplayTransport)
			{
				MessageBox.Show(Txt.T("This is a recording, not a car. Nothing can be written to it."), Txt.T("Replay"), MessageBoxButtons.OK, MessageBoxIcon.Information);
				return true;
			}
			if (this.trans is J2534Transport)
			{
				MessageBox.Show(Txt.T("The J2534 connection is read-only in this build. Writing, unlocking and clearing fault codes are blocked."), Txt.T("J2534 read-only"), MessageBoxButtons.OK, MessageBoxIcon.Information);
				return true;
			}
			return false;
		}
		// The units of a car pack (MainList.cs) are only read, with every kind of cable.
		private bool OnlyReads()
		{
			if (this.curMod == null || this.curMod.Car == null) { return false; }
			MessageBox.Show(Txt.T("This program only reads this module. Clearing codes and rebooting it are not possible here."), this.curMod.Id, MessageBoxButtons.OK, MessageBoxIcon.Information);
			return true;
		}

		private bool Demo()
		{
			return this.cbTrans.SelectedIndex == 1;
		}

		// Token: 0x06000072 RID: 114 RVA: 0x0000539C File Offset: 0x0000359C
		public MainForm()
		{
			this.Text = AppInfo.Name;
			base.Width = 1180;
			base.Height = 760;
			base.StartPosition = FormStartPosition.CenterScreen;
			this.Font = new Font(Plat.UiFont, 9f);
			try
			{
				string text = Plat.Res("logo.png");
				string text2 = Plat.Res("app.ico");
				if (File.Exists(text))
				{
					using (Bitmap bitmap = new Bitmap(text))
					{
						using (Bitmap bitmap2 = new Bitmap(bitmap, 32, 32))
						{
							base.Icon = Icon.FromHandle(bitmap2.GetHicon());
						}
					}
				}
				else if (File.Exists(text2))
				{
					base.Icon = new Icon(text2);
				}
			}
			catch
			{
			}
			Panel top = new Panel
			{
				Dock = DockStyle.Top,
				Height = 44
			};
			this.cbTrans = new ComboBox
			{
				Left = 10,
				Top = 10,
				Width = 130,
				DropDownStyle = ComboBoxStyle.DropDownList
			};
			this.cbTrans.Items.Add("Arduino");
			this.cbTrans.Items.Add("Demo");
			this.cbTrans.Items.Add("J2534");
			this.cbTrans.SelectedIndex = 0;
			this.cbTrans.SelectedIndexChanged += delegate(object s, EventArgs e)
			{
				if (this.trans != null && this.trans.IsOpen)
				{
					this.Connect();
				}
				bool visible2 = this.cbTrans.SelectedIndex == 0;
				this.cbPort.Visible = visible2 || this.J2534Sel();
				this.btnAuto.Visible = visible2;
				this.RefreshPorts();
				if (this.cbTrans.SelectedItem != null)
				{
					Cfg.Transport = this.cbTrans.SelectedItem.ToString();
				}
			};
			this.cbPort = new ComboBox
			{
				Left = 146,
				Top = 10,
				Width = 100,
				DropDownWidth = 380,
				DropDownStyle = ComboBoxStyle.DropDownList
			};
			this.btnAuto = new Button
			{
				Left = 252,
				Top = 9,
				Width = 80
			};
			this.btnAuto.Click += delegate(object s, EventArgs e)
			{
				this.AutoDetect();
			};
			this.btnConn = new Button
			{
				Left = 338,
				Top = 9,
				Width = 100
			};
			this.btnConn.Click += delegate(object s, EventArgs e)
			{
				this.Connect();
			};
			this.lblStatus = new Label
			{
				Left = 446,
				Top = 13,
				Width = 230,
				AutoEllipsis = true
			};
			this.btnLog = new Button
			{
				Left = 682,
				Top = 9,
				Width = 150
			};
			this.btnLog.Click += delegate(object s, EventArgs e)
			{
				this.logPanel.Visible = !this.logPanel.Visible;
				this.UpdateLogBtn();
			};
			this.chkDecoded = new CheckBox
			{
				Left = 842,
				Top = 13,
				Width = 170,
				AutoSize = false,
				Checked = Cfg.OnlyDecoded,
				ForeColor = Theme.Text,
				BackColor = Theme.Panel,
				FlatStyle = FlatStyle.Flat
			};
			this.chkDecoded.CheckedChanged += delegate(object s, EventArgs e)
			{
				Cfg.OnlyDecoded = this.chkDecoded.Checked;
				Cfg.Save();
				this.Render();
			};
			this.cbLang = new ComboBox { Top = 10, Width = 130, DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 24 };
			this.FillLanguages();
			// Look at the files again, so a language that is being made can be tried without a restart.
			this.cbLang.DropDown += delegate(object s, EventArgs e) { this.ReadLanguages(); };
			this.cbLang.SelectionChangeCommitted += delegate(object s, EventArgs e) { this.SetLang(((Language)this.cbLang.SelectedItem).Code); };
			top.Controls.AddRange(new Control[]
			{
				this.cbTrans,
				this.cbPort,
				this.btnAuto,
				this.btnConn,
				this.lblStatus,
				this.btnLog,
				this.chkDecoded,
				this.cbLang
			});
			top.Resize += delegate(object s, EventArgs e)
			{
				this.cbLang.Left = top.Width - 140;
			};
			Panel row2 = new Panel
			{
				Dock = DockStyle.Top,
				Height = 66
			};
			this.lblMod = new Label
			{
				Left = 10,
				Top = 24,
				Width = 56
			};
			this.cbModule = new ComboBox
			{
				Left = 68,
				Top = 21,
				Width = 270,
				DropDownWidth = 560,
				MaxDropDownItems = 24,
				DropDownStyle = ComboBoxStyle.DropDownList
			};
			this.cbModule.SelectedIndexChanged += delegate(object s, EventArgs e)
			{
				this.SelectModule();
			};
			this.btnRead = new Button
			{
				Left = 346,
				Top = 20,
				Width = 84,
				Height = 26
			};
			this.btnRead.Click += delegate(object s, EventArgs e)
			{
				this.DoReadAll();
			};
			this.btnScan = new Button
			{
				Left = 434,
				Top = 20,
				Width = 88,
				Height = 26
			};
			this.btnScan.Click += delegate(object s, EventArgs e)
			{
				this.DoScan();
			};
			this.btnFull = new Button { Left = 526, Top = 20, Width = 124, Height = 26 };
			this.btnFull.Click += delegate(object s, EventArgs e) { this.ShowCodes(true); };
			this.btnWrite = new Button
			{
				Left = 654,
				Top = 20,
				Width = 100,
				Height = 26,
				Enabled = false
			};
			this.btnWrite.Click += delegate(object s, EventArgs e)
			{
				this.DoWrite();
			};
			this.btnDtcR = new Button
			{
				Left = 758,
				Top = 20,
				Width = 108,
				Height = 26
			};
			this.btnDtcR.Click += delegate(object s, EventArgs e)
			{
				this.DoDtc(false);
			};
			this.btnDtcC = new Button
			{
				Left = 870,
				Top = 20,
				Width = 112,
				Height = 26
			};
			this.btnDtcC.Click += delegate(object s, EventArgs e)
			{
				this.DoDtc(true);
			};
			this.btnPin = new Button
			{
				Left = 986,
				Top = 20,
				Width = 100,
				Height = 26,
				Visible = Cfg.Pin
			};
			this.btnPin.Click += delegate(object s, EventArgs e)
			{
				this.OpenPin();
			};
			row2.Controls.AddRange(new Control[]
			{
				this.lblMod,
				this.cbModule,
				this.btnRead,
				this.btnScan,
				this.btnFull,
				this.btnWrite,
				this.btnDtcR,
				this.btnDtcC,
				this.btnPin
			});
			this.logo = new PictureBox
			{
				Width = 60,
				Height = 60,
				Top = 3,
				SizeMode = PictureBoxSizeMode.Zoom,
				Anchor = (AnchorStyles.Top | AnchorStyles.Right)
			};
			try
			{
				string text = Plat.Res("logo.png");
				if (File.Exists(text))
				{
					this.logo.Image = Image.FromFile(text);
				}
			}
			catch
			{
			}
			row2.Controls.Add(this.logo);
			this.logo.BringToFront();
			MenuStrip menuStrip = new MenuStrip();
			this.menuTools = new ToolStripMenuItem();
			this.menuRestore = new ToolStripMenuItem();
			this.menuRestore.Click += delegate(object s, EventArgs e)
			{
				this.RestoreBackup();
			};
			this.menuView = new ToolStripMenuItem();
			this.menuView.Click += delegate(object s, EventArgs e)
			{
				this.ViewBackup();
			};
			this.menuExport = new ToolStripMenuItem();
			this.menuExport.Click += delegate(object s, EventArgs e) { this.ExportConfig(); };
			this.menuSave = new ToolStripMenuItem();
			this.menuSave.Click += delegate(object s, EventArgs e) { this.SaveConfigManual(); };
			this.menuCompare = new ToolStripMenuItem();
			this.menuCompare.Click += delegate(object s, EventArgs e) { this.CompareBackups(); };
			this.menuClone = new ToolStripMenuItem();
			this.menuClone.Click += delegate(object s, EventArgs e) { this.CloneFromReference(); };
			this.menuBackupAll = new ToolStripMenuItem();
			this.menuBackupAll.Click += delegate(object s, EventArgs e) { this.DoBackupAll(); };
			this.menuSecured = new ToolStripMenuItem();
			this.menuSecured.Click += delegate(object s, EventArgs e) { this.ShowSecuredPanel(); };
			this.menuReset = new ToolStripMenuItem();
			this.menuReset.Click += delegate(object s, EventArgs e) { this.DoEcuReset(); };
			this.menuSearchAll = new ToolStripMenuItem();
			this.menuSearchAll.Click += delegate(object s, EventArgs e) { this.SearchAllEcus(); };
			this.menuProfiles = new ToolStripMenuItem();
			ToolStripMenuItem pAcc = new ToolStripMenuItem("ACC + LPA");
			pAcc.Click += delegate(object s, EventArgs e) { this.ApplyProfile("ACC", "ACC + LPA"); };
			ToolStripMenuItem pPark = new ToolStripMenuItem(Txt.T("Park Assist"));
			pPark.Click += delegate(object s, EventArgs e) { this.ApplyProfile("PARK", Txt.T("Park Assist")); };
			this.menuProfiles.DropDownItems.Add(pAcc);
			this.menuProfiles.DropDownItems.Add(pPark);
			this.AddCarMenu();
			this.menuTools.DropDownItems.Add(this.menuView);
			this.menuTools.DropDownItems.Add(this.menuExport);
			this.menuTools.DropDownItems.Add(this.menuSave);
			this.menuTools.DropDownItems.Add(this.menuBackupAll);
			this.menuTools.DropDownItems.Add(this.menuCompare);
			this.menuTools.DropDownItems.Add(this.menuClone);
			this.menuTools.DropDownItems.Add(this.menuSearchAll);
			this.menuTools.DropDownItems.Add(this.menuSecured);
			this.menuTools.DropDownItems.Add(this.menuReset);
			// Valmiit profiilit piilotettu valikosta (arvot epavarmoja / mahd. virheellisia). ApplyProfile + menuProfiles jaavat koodiin.
			// this.menuTools.DropDownItems.Add(this.menuProfiles);
			this.menuClassic = new ToolStripMenuItem();
			this.menuClassic.Click += delegate(object s, EventArgs e) { this.ShowClassicBsi(); };
			this.menuTools.DropDownItems.Add(this.menuClassic);
			this.menuMapped = new ToolStripMenuItem();
			this.menuMapped.Click += delegate(object s, EventArgs e) { this.BuildMappedZones(); };
			this.menuTools.DropDownItems.Add(this.menuMapped);
			this.menuDoors = new ToolStripMenuItem();
			this.menuDoors.Click += delegate(object s, EventArgs e) { this.ShowDoors(); };
			this.menuTools.DropDownItems.Add(this.menuDoors);
			this.menuLocks = new ToolStripMenuItem();
			this.menuLocks.Click += delegate(object s, EventArgs e) { this.ShowLocks(); };
			this.menuTools.DropDownItems.Add(this.menuLocks);
			this.menuTools.DropDownItems.Add(this.menuRestore);
			this.menuTools.DropDownItems.Add(new ToolStripSeparator());
			this.menuTools.DropDownItems.Add(this.menuLang);
			this.menuTools.DropDownItems.Add(this.menuAbout);
			menuStrip.Items.Add(this.menuTools);
			this.pnlFields = new DBFlowPanel
			{
				Dock = DockStyle.Fill,
				AutoScroll = true,
				FlowDirection = FlowDirection.TopDown,
				WrapContents = false,
				BorderStyle = BorderStyle.FixedSingle
			};
			this.logPanel = new Panel
			{
				Dock = DockStyle.Bottom,
				Height = 190,
				Padding = new Padding(1, 1, 1, 1)
			};
			this.txtLog = new TextBox
			{
				Dock = DockStyle.Fill,
				Multiline = true,
				ScrollBars = ScrollBars.Vertical,
				ReadOnly = true,
				BackColor = Color.Black,
				ForeColor = Color.LightGreen,
				Font = new Font(Plat.MonoFont, 8.5f)
			};
			this.logPanel.Controls.Add(this.txtLog);
			Panel panel = new Panel
			{
				Dock = DockStyle.Bottom,
				Height = 24,
				BackColor = Color.FromArgb(245, 245, 245)
			};
			LinkLabel linkLabel = new LinkLabel
			{
				Left = 8,
				Top = 4,
				AutoSize = true,
				Text = Txt.T("\u2615 Support: buymeacoffee.com/plagufin")
			};
			linkLabel.LinkClicked += delegate(object s, LinkLabelLinkClickedEventArgs e)
			{
				try
				{
					Plat.OpenUrl("https://www.buymeacoffee.com/plagufin");
				}
				catch
				{
				}
			};
			LinkLabel linkLabel2 = new LinkLabel
			{
				Left = 330,
				Top = 4,
				AutoSize = true,
				Text = AppInfo.Name + " " + AppInfo.Version + ", " + AppInfo.BasedOn
			};
			linkLabel2.LinkClicked += delegate(object s, LinkLabelLinkClickedEventArgs e)
			{
				try
				{
					Plat.OpenUrl(AppInfo.Upstream);
				}
				catch
				{
				}
			};
			panel.Controls.Add(linkLabel);
			panel.Controls.Add(linkLabel2);
			Panel fieldsHost = new Panel
			{
				Dock = DockStyle.Fill,
				Padding = new Padding(1, 1, 1, 1)
			};
			this.fieldsHost = fieldsHost;
			fieldsHost.Controls.Add(this.pnlFields);
			Panel searchPanel = new Panel { Dock = DockStyle.Top, Height = 30 };
			this.lblSearch = new Label { Left = 6, Top = 7, Width = 92, Text = "", ForeColor = Theme.Sub, AutoSize = false };
			this.txtSearch = new TextBox { Left = 100, Top = 4, Width = 300, BorderStyle = BorderStyle.FixedSingle };
			// Re-rendering builds a control per field, so wait for a pause in typing instead of
			// rebuilding the whole list on every keystroke.
			System.Windows.Forms.Timer searchDelay = new System.Windows.Forms.Timer { Interval = 250 };
			searchDelay.Tick += delegate(object es, EventArgs ee) { searchDelay.Stop(); this.Render(); };
			this.txtSearch.TextChanged += delegate(object es, EventArgs ee) { searchDelay.Stop(); searchDelay.Start(); };
			searchPanel.Controls.Add(this.lblSearch);
			searchPanel.Controls.Add(this.txtSearch);
			this.lblCar = new LinkLabel { Left = 420, Top = 7, Width = 700, Height = 18, AutoEllipsis = true };
			this.lblCar.LinkClicked += delegate(object s, LinkLabelLinkClickedEventArgs e) { this.PickCar(); };
			searchPanel.Controls.Add(this.lblCar);
			fieldsHost.Controls.Add(searchPanel);
			base.Controls.Add(fieldsHost);
			base.Controls.Add(this.logPanel);
			base.Controls.Add(panel);
			base.Controls.Add(row2);
			base.Controls.Add(top);
			base.Controls.Add(menuStrip);
			base.MainMenuStrip = menuStrip;
			Cfg.Load();
			this.btnPin.Visible = Cfg.Pin;
			if (this.chkDecoded != null)
			{
				this.chkDecoded.Checked = Cfg.OnlyDecoded;
			}
			int num = this.cbTrans.Items.IndexOf(Cfg.Transport);
			if (num >= 0)
			{
				this.cbTrans.SelectedIndex = num;
			}
			bool visible = this.cbTrans.SelectedIndex == 0;
			this.cbPort.Visible = visible || this.J2534Sel();
			this.btnAuto.Visible = visible;
			this.RefreshPorts();
			if (!string.IsNullOrEmpty(Cfg.Port) && this.cbPort.Items.Contains(Cfg.Port))
			{
				this.cbPort.SelectedItem = Cfg.Port;
			}
			if (!string.IsNullOrEmpty(Cfg.Car)) { this.How(LastTime, ""); }
			this.ApplyTheme(menuStrip);
			this.PopulateModules(Data.Modules);
			this.SetLang(this.lang);
			base.FormClosing += delegate(object s, FormClosingEventArgs e)
			{
				Cfg.Lang = Txt.Current.Code;
				if (this.cbTrans.SelectedItem != null)
				{
					Cfg.Transport = this.cbTrans.SelectedItem.ToString();
				}
				if (this.cbPort.SelectedItem != null)
				{
					Cfg.Port = this.cbPort.SelectedItem.ToString();
				}
				Cfg.Save();
			};
			// Give the J2534 adapter back before the program ends. Without this, closing the window
			// while a job ran cut a command in half, and the next program's first open failed.
			base.FormClosed += delegate(object s, FormClosedEventArgs e)
			{
				Recorder.Stop();
				J2534Transport j = this.trans as J2534Transport;
				if (j == null) { return; }
				try { j.Close(); } catch { }
				// Stop here: a job still running would report its result to a window that is gone.
				Environment.Exit(0);
			};
			base.Shown += delegate(object s, EventArgs e)
			{
				string bdir = Path.Combine(Plat.DataDir, "backup");
				int moved = 0;
				foreach (string old in Plat.OldBackupDirs) { moved += Plat.CopyOldBackups(old, bdir); }
				if (Txt.Problems.Length > 0) { this.L(Txt.F("Languages: {0}", Txt.Problems)); }
				if (Cars.Problems.Length > 0) { this.L(Txt.F("Car packs: {0}", Cars.Problems)); }
				this.L(Txt.F("Backups: {0}{1}", bdir, (moved > 0) ? ("  (+" + moved + ")") : ""));
				this.cbLang.Left = top.Width - 140;
				this.logo.Left = row2.Width - 80;
				// Before the window was shown the log counted as hidden.
				this.UpdateLogBtn();
			};
		}

		// Token: 0x06000073 RID: 115 RVA: 0x0000615C File Offset: 0x0000435C
		private void ApplyTheme(MenuStrip menu)
		{
			this.BackColor = Theme.Bg;
			this.ThemeWalk(this);
			this.pnlFields.BackColor = Theme.Bg;
			this.pnlFields.BorderStyle = BorderStyle.None;
			if (this.fieldsHost != null)
			{
				this.fieldsHost.BackColor = Theme.Border;
			}
			this.logPanel.BackColor = Theme.Border;
			this.logPanel.Padding = new Padding(1, 1, 1, 1);
			this.txtLog.BackColor = Theme.Input;
			this.txtLog.ForeColor = Theme.Cyan;
			this.txtLog.Font = Theme.Mono(8.5f);
			this.txtLog.BorderStyle = BorderStyle.None;
			Theme.Btn(this.btnConn, Theme.Blue, Color.White);
			Theme.Btn(this.btnAuto, Theme.Card, Theme.Text);
			Theme.Btn(this.btnLog, Theme.Card, Theme.Text);
			Theme.Btn(this.btnRead, Theme.Blue, Color.White);
			Theme.Btn(this.btnScan, Theme.Blue, Color.White);
			Theme.Btn(this.btnFull, Theme.Green, Color.Black);
			Theme.Btn(this.btnWrite, Theme.Amber, Color.Black);
			Theme.Btn(this.btnDtcR, Theme.Card, Theme.Text);
			Theme.Btn(this.btnDtcC, Theme.Red, Color.White);
			Theme.Btn(this.btnPin, Theme.Amber, Color.Black);
			this.cbTrans.FlatStyle = (this.cbPort.FlatStyle = (this.cbModule.FlatStyle = FlatStyle.Flat));
			this.cbTrans.BackColor = (this.cbPort.BackColor = (this.cbModule.BackColor = Theme.Input));
			this.cbTrans.ForeColor = (this.cbPort.ForeColor = (this.cbModule.ForeColor = Theme.Text));
			this.cbModule.Font = Theme.Mono(9f);
			if (menu != null)
			{
				menu.BackColor = Theme.Panel;
				menu.ForeColor = Theme.Text;
				menu.Renderer = new ToolStripProfessionalRenderer(new DarkMenu());
				foreach (object obj in menu.Items)
				{
					ToolStripItem toolStripItem = (ToolStripItem)obj;
					toolStripItem.ForeColor = Theme.Text;
					ToolStripMenuItem toolStripMenuItem = toolStripItem as ToolStripMenuItem;
					if (toolStripMenuItem != null)
					{
						foreach (object obj2 in toolStripMenuItem.DropDownItems)
						{
							ToolStripItem toolStripItem2 = (ToolStripItem)obj2;
							toolStripItem2.BackColor = Theme.Panel;
							toolStripItem2.ForeColor = Theme.Text;
						}
					}
				}
			}
		}

		// Token: 0x06000074 RID: 116 RVA: 0x00006478 File Offset: 0x00004678
		private void ThemeWalk(Control c)
		{
			foreach (object obj in c.Controls)
			{
				Control control = (Control)obj;
				if (!(control is Button) && !(control is PictureBox))
				{
					if (control is LinkLabel)
					{
						LinkLabel linkLabel = (LinkLabel)control;
						linkLabel.LinkColor = Theme.Cyan;
						linkLabel.ActiveLinkColor = Theme.Amber;
						linkLabel.ForeColor = Theme.Sub;
						linkLabel.BackColor = Color.Transparent;
					}
					else if (control is TextBox)
					{
						control.BackColor = Theme.Input;
						control.ForeColor = Theme.Text;
					}
					else if (control is ComboBox)
					{
						control.BackColor = Theme.Input;
						control.ForeColor = Theme.Text;
					}
					else if (control is ListBox)
					{
						control.BackColor = Theme.Input;
						control.ForeColor = Theme.Text;
					}
					else if (control is Label)
					{
						control.ForeColor = Theme.Text;
						control.BackColor = Color.Transparent;
					}
					else if (control is FlowLayoutPanel)
					{
						control.BackColor = Theme.Bg;
					}
					else if (control is Panel)
					{
						control.BackColor = Theme.Panel;
					}
				}
				this.ThemeWalk(control);
			}
		}

		// Token: 0x06000075 RID: 117 RVA: 0x0000665C File Offset: 0x0000485C
		private void FillLanguages()
		{
			this.cbLang.Items.Clear();
			foreach (Language x in Txt.All) { this.cbLang.Items.Add(x); }
			this.cbLang.SelectedItem = Txt.Current;
		}

		// Reads the files again, so a translator sees a change without a restart.
		private void ReadLanguages()
		{
			string before = Txt.Problems;
			Txt.Load();
			if (Txt.Problems.Length > 0 && Txt.Problems != before) { this.L(Txt.F("Languages: {0}", Txt.Problems)); }
			this.FillLanguages();
		}

		// Puts a file with every text in the user's data folder, ready to be translated.
		private void AddLanguage()
		{
			string dir = Path.Combine(Plat.DataDir, "lang"), file = Path.Combine(dir, "template.json");
			try
			{
				Directory.CreateDirectory(dir);
				File.Copy(Path.Combine(Path.Combine(Plat.AppDir, "lang"), "template.json"), file, true);
			}
			catch (Exception ex) { MessageBox.Show(this, Txt.F("Could not save: {0}", ex.Message), this.Text); return; }
			MessageBox.Show(this, Txt.F("This file has every text of the program:\n{0}\n\n1. Rename it to the code of the language, such as de.json or pt.json.\n2. Open it in Notepad. Put the name of the language behind \"language\", and a translation between the empty quotes behind each text. What you leave empty stays English. Keep {{0}}, {{1}} and so on.\n3. Pick the language at the top right of this window. Pick it again to see later changes.", file), Txt.T("Add a language"), MessageBoxButtons.OK, MessageBoxIcon.Information);
			try { Plat.OpenUrl(dir); } catch { }
		}

		private void SetLang(string l)
		{
			Txt.Use(l);
			Cfg.Lang = Txt.Current.Code;
			this.FillLanguages();
			this.NameModules();
			this.btnAuto.Text = Txt.T("Autodetect");
			this.btnConn.Text = ((this.trans != null && this.trans.IsOpen) ? (Txt.T("Disconnect")) : (Txt.T("Connect")));
			this.lblMod.Text = Txt.T("ECU:");
			this.btnRead.Text = Txt.T("Read");
			this.btnScan.Text = Txt.T("Scan");
			this.btnWrite.Text = Txt.T("Write");
			this.btnDtcR.Text = Txt.T("Read DTC");
			this.btnDtcC.Text = Txt.T("Clear DTC");
			this.btnPin.Text = Txt.T("Read PIN");
			if (this.menuTools != null)
			{
				this.menuTools.Text = Txt.T("Tools");
			}
			if (this.menuRestore != null)
			{
				this.menuRestore.Text = Txt.T("Restore config from backup\u2026");
			}
			{
				if (this.menuView != null) { this.menuView.Text = Txt.T("View backup"); }
				if (this.menuProfiles != null) { this.menuProfiles.Text = Txt.T("Ready profiles (write all modules)"); }
				if (this.menuClassic != null) { this.menuClassic.Text = Txt.T("Classic BSI (2004)..."); }
				if (this.menuMapped != null) { this.menuMapped.Text = Txt.T("Build mapped zones (35 table)"); }
				if (this.menuDoors != null) { this.menuDoors.Text = Txt.T("Sliding doors (MDPLC): live view and test\u2026"); }
				if (this.menuLocks != null) { this.menuLocks.Text = Txt.T("Central locking (BSI): live view and test\u2026"); }
				if (this.menuExport != null) { this.menuExport.Text = Txt.T("Export read config (.txt)"); }
				if (this.menuSave != null) { this.menuSave.Text = Txt.T("Save configuration (.csv backup)"); }
				if (this.menuCompare != null) { this.menuCompare.Text = Txt.T("Compare backups"); }
				if (this.menuClone != null) { this.menuClone.Text = Txt.T("Clone from reference dump\u2026"); }
				if (this.menuBackupAll != null) { this.menuBackupAll.Text = Txt.T("Full-vehicle backup"); }
				if (this.menuSecured != null) { this.menuSecured.Text = Txt.T("Secured / traceability (2901/2104\u2026)"); }
				if (this.menuReset != null) { this.menuReset.Text = Txt.T("Reboot selected ECU"); }
				if (this.menuSearchAll != null) { this.menuSearchAll.Text = Txt.T("Search zones across ECUs\u2026"); }
			}
			if ((this.trans == null || !this.trans.IsOpen) && !this.busy)
			{
				this.lblStatus.Text = Txt.T("Not connected");
				this.lblStatus.ForeColor = Theme.Red;
			}
			else if (!this.busy) { this.lblStatus.Text = Txt.F("Connected {0}", this.ConnTarget()); }
			if (this.lblSearch != null) { this.lblSearch.Text = Txt.T("Search:"); }
			this.ShowCarTexts();
			this.UpdateLogBtn();
			foreach (Control c in new Control[] { this.btnConn, this.btnFull, this.lblSearch }) { Theme.Fit(c.Parent); }
			this.Render();
		}

		// Token: 0x06000076 RID: 118 RVA: 0x0000687C File Offset: 0x00004A7C
		private void UpdateLogBtn()
		{
			if (this.btnLog != null && this.logPanel != null)
			{
				this.btnLog.Text = (this.logPanel.Visible ? (Txt.T("Hide log")) : (Txt.T("Show log")));
			}
			if (this.chkDecoded != null)
			{
				this.chkDecoded.Text = Txt.T("Decoded only");
			}
		}
		// The word in front of a problem in the log.
		private string Er { get { return Txt.T("ERROR"); } }

		// The word in front of a value that didn't read back as written.
		private string Check { get { return Txt.T("CHECK "); } }

		private Module securedMod;
		private class ProfOp { public string Zone; public string Set; public int At = -1; public string Val; }
		private class ProfMod { public string Name; public string Tx; public string Rx; public string Key; public string Trace; public List<ProfOp> Ops = new List<ProfOp>(); }

		// Token: 0x04000040 RID: 64
		private ComboBox cbTrans;

		private ComboBox cbLang;

		// Token: 0x04000041 RID: 65
		private ComboBox cbPort;

		// Token: 0x04000042 RID: 66
		private ComboBox cbModule;

		// Token: 0x04000043 RID: 67
		private DBFlowPanel pnlFields;

		// One tooltip component for every field row (was one new ToolTip window per row, per render).
		private readonly ToolTip fieldTips = new ToolTip();

		// Double-buffered FlowLayoutPanel with WM_SETREDRAW batch updates. Rendering ~300
		// zones used to add hundreds of child controls one by one, each triggering a paint
		// + relayout (seconds of flicker). BeginUpdate/EndUpdate suppress painting for the
		// whole rebuild and repaint once at the end; DoubleBuffered removes the flicker.
		private sealed class DBFlowPanel : FlowLayoutPanel
		{
			[DllImport("user32.dll")]
			private static extern int SendMessage(IntPtr hWnd, int msg, bool wParam, int lParam);
			private const int WM_SETREDRAW = 11;
			public DBFlowPanel() { this.DoubleBuffered = true; }
			public void BeginUpdate()
			{
				if (Plat.IsUnix) { this.SuspendLayout(); return; }
				if (this.IsHandleCreated) { SendMessage(this.Handle, WM_SETREDRAW, false, 0); }
			}
			public void EndUpdate()
			{
				if (Plat.IsUnix) { this.ResumeLayout(true); this.Invalidate(true); return; }
				if (this.IsHandleCreated) { SendMessage(this.Handle, WM_SETREDRAW, true, 0); }
				this.Invalidate(true);
			}
		}

		// Token: 0x04000044 RID: 68
		private TextBox txtLog;

		// Token: 0x04000045 RID: 69
		private Button btnAuto;

		// Token: 0x04000046 RID: 70
		private Button btnConn;

		// Token: 0x04000047 RID: 71
		private Button btnRead;

		// Token: 0x04000048 RID: 72
		private Button btnScan;

		// Token: 0x04000049 RID: 73
		private Button btnWrite;

		// Token: 0x0400004A RID: 74
		private Button btnDtcR;

		// Token: 0x0400004B RID: 75
		private Button btnDtcC;

		// Token: 0x0400004C RID: 76
		private Button btnPin;

		// Token: 0x0400004D RID: 77
		private Button btnLog;

		// Token: 0x0400004E RID: 78
		private Panel logPanel;

		private Panel fieldsHost;

			private TextBox txtSearch;

			private Label lblSearch;

		private CheckBox chkDecoded;

		// Token: 0x0400004F RID: 79
		private Label lblStatus;

		// Token: 0x04000050 RID: 80
		private Label lblMod;

		// Token: 0x04000053 RID: 83
		private PictureBox logo;

		// Token: 0x04000058 RID: 88
		private ITransport trans;

		// Token: 0x04000059 RID: 89
		private Module curMod;

		// Token: 0x0400005A RID: 90
		private List<ZoneView> views = new List<ZoneView>();

		// Token: 0x0400005B RID: 91
		private List<Module> shown = new List<Module>();

		// Token: 0x0400005C RID: 92
		private string lang { get { return Txt.Current.Code; } }

		// Token: 0x0400005D RID: 93
		private bool busy = false;

		// Token: 0x0400005E RID: 94
		private string vin = "";

		// Token: 0x0400005F RID: 95
		private ToolStripMenuItem menuTools;

		// Token: 0x04000060 RID: 96
		private ToolStripMenuItem menuRestore;

		// Token: 0x04000061 RID: 97

		private ToolStripMenuItem menuClassic;

		private ToolStripMenuItem menuMapped;


			private ToolStripMenuItem menuView;

			private ToolStripMenuItem menuProfiles;

			private ToolStripMenuItem menuExport;

			private ToolStripMenuItem menuSave;

			private ToolStripMenuItem menuCompare;

			private ToolStripMenuItem menuClone;

			private ToolStripMenuItem menuBackupAll;

			private ToolStripMenuItem menuSecured;

			private ToolStripMenuItem menuReset;

			private ToolStripMenuItem menuSearchAll;
	}
}
