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
		// Token: 0x0600006E RID: 110 RVA: 0x00004E08 File Offset: 0x00003008
		private string T(string key)
		{
			Dictionary<string, string> dictionary = new Dictionary<string, string>
			{
				{
					"auto",
					"Autodetect"
				},
				{
					"conn",
					"Yhdist\u00e4"
				},
				{
					"disc",
					"Katkaise"
				},
				{
					"noconn",
					"Ei yhteytt\u00e4"
				},
				{
					"module",
					"Ohjainlaite (ECU):"
				},
				{
					"read",
					"Lue"
				},
				{
					"scan",
					"Skannaa"
				},
				{
					"write",
					"Kirjoita"
				},
				{
					"dtcr",
					"Lue DTC"
				},
				{
					"dtcc",
					"Tyhjenn\u00e4 DTC"
				},
				{
					"connto",
					"Yhdistetty "
				},
				{
					"pin",
					"Lue PIN"
				},
				{
					"tools",
					"Ty\u00f6kalut"
				},
				{
					"restore",
					"Palauta konfiguraatio backupista\u2026"
				},
				{
					"ripper",
					"Diagbox DataRipper (rippaa selitteet)"
				}
			};
			Dictionary<string, string> dictionary2 = new Dictionary<string, string>
			{
				{
					"auto",
					"Autodetect"
				},
				{
					"conn",
					"Connect"
				},
				{
					"disc",
					"Disconnect"
				},
				{
					"noconn",
					"Not connected"
				},
				{
					"module",
					"ECU:"
				},
				{
					"read",
					"Read"
				},
				{
					"scan",
					"Scan"
				},
				{
					"write",
					"Write"
				},
				{
					"dtcr",
					"Read DTC"
				},
				{
					"dtcc",
					"Clear DTC"
				},
				{
					"connto",
					"Connected "
				},
				{
					"pin",
					"Read PIN"
				},
				{
					"tools",
					"Tools"
				},
				{
					"restore",
					"Restore config from backup\u2026"
				},
				{
					"ripper",
					"Diagbox DataRipper (rip descriptions)"
				}
			};
			Dictionary<string, string> dictionary3 = (this.lang == "fi") ? dictionary : dictionary2;
			return dictionary3.ContainsKey(key) ? dictionary3[key] : key;
		}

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
				MessageBox.Show((this.lang == "fi") ? "T\u00e4lle ohjainlaitteelle ei ole avausavainta, joten kirjoitus ei ole mahdollista." : "There is no unlock key for this ECU, so writing is not possible. Reading still works.", "No unlock key", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return true;
			}
			return false;
		}

		// J2534 is read-only in this build. Called at the start of every action that writes to a car.
		private bool BlockedReadOnly()
		{
			if (this.trans is ReplayTransport)
			{
				MessageBox.Show((this.lang == "fi") ? "T\u00e4m\u00e4 on tallenne, ei auto." : "This is a recording, not a car. Nothing can be written to it.", "Replay", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return true;
			}
			if (this.trans is J2534Transport)
			{
				MessageBox.Show((this.lang == "fi") ? "J2534-yhteys on t\u00e4ss\u00e4 versiossa vain luku. Kirjoitus, avaus ja vikakoodien tyhjennys on estetty." : "The J2534 connection is read-only in this build. Writing, unlocking and clearing fault codes are blocked.", "J2534 read-only", MessageBoxButtons.OK, MessageBoxIcon.Information);
				return true;
			}
			return false;
		}
		// The units of a car pack (MainList.cs) are only read, with every kind of cable.
		private bool OnlyReads()
		{
			if (this.curMod == null || this.curMod.Car == null) { return false; }
			MessageBox.Show((this.lang == "fi") ? "T\u00e4m\u00e4 moduuli on vain luku." : "This program only reads this module. Clearing codes and rebooting it are not possible here.", this.curMod.Id, MessageBoxButtons.OK, MessageBoxIcon.Information);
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
			this.fiOn = Flags.Fi();
			this.fiOff = Flags.Dim(this.fiOn);
			this.gbOn = Flags.Gb();
			this.gbOff = Flags.Dim(this.gbOn);
			this.flagFi = new PictureBox
			{
				Width = 28,
				Height = 18,
				Top = 12,
				Image = this.fiOn,
				Cursor = Cursors.Hand
			};
			this.flagGb = new PictureBox
			{
				Width = 28,
				Height = 18,
				Top = 12,
				Image = this.gbOn,
				Cursor = Cursors.Hand
			};
			this.flagFi.Click += delegate(object s, EventArgs e)
			{
				this.SetLang("fi");
			};
			this.flagGb.Click += delegate(object s, EventArgs e)
			{
				this.SetLang("en");
			};
			top.Controls.AddRange(new Control[]
			{
				this.cbTrans,
				this.cbPort,
				this.btnAuto,
				this.btnConn,
				this.lblStatus,
				this.btnLog,
				this.chkDecoded,
				this.flagFi,
				this.flagGb
			});
			top.Resize += delegate(object s, EventArgs e)
			{
				this.flagGb.Left = top.Width - 40;
				this.flagFi.Left = top.Width - 74;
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
				Width = 120
			};
			this.cbModule = new ComboBox
			{
				Left = 132,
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
				Left = 410,
				Top = 20,
				Width = 72,
				Height = 26
			};
			this.btnRead.Click += delegate(object s, EventArgs e)
			{
				this.DoReadAll();
			};
			this.btnScan = new Button
			{
				Left = 486,
				Top = 20,
				Width = 80,
				Height = 26
			};
			this.btnScan.Click += delegate(object s, EventArgs e)
			{
				this.DoScan();
			};
			this.btnFull = new Button { Left = 570, Top = 20, Width = 96, Height = 26 };
			this.btnFull.Click += delegate(object s, EventArgs e) { this.ShowCodes(true); };
			this.btnWrite = new Button
			{
				Left = 670,
				Top = 20,
				Width = 92,
				Height = 26,
				Enabled = false
			};
			this.btnWrite.Click += delegate(object s, EventArgs e)
			{
				this.DoWrite();
			};
			this.btnDtcR = new Button
			{
				Left = 766,
				Top = 20,
				Width = 84,
				Height = 26
			};
			this.btnDtcR.Click += delegate(object s, EventArgs e)
			{
				this.DoDtc(false);
			};
			this.btnDtcC = new Button
			{
				Left = 854,
				Top = 20,
				Width = 96,
				Height = 26
			};
			this.btnDtcC.Click += delegate(object s, EventArgs e)
			{
				this.DoDtc(true);
			};
			this.btnPin = new Button
			{
				Left = 954,
				Top = 20,
				Width = 92,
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
			ToolStripMenuItem pPark = new ToolStripMenuItem("Park Assist");
			pPark.Click += delegate(object s, EventArgs e) { this.ApplyProfile("PARK", "Park Assist"); };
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
				Text = "\u2615 Support: buymeacoffee.com/plagufin"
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
			this.lang = Cfg.Lang;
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
			if (!string.IsNullOrEmpty(Cfg.Car)) { this.How("used last time", "viimeksi k\u00e4ytetty"); }
			this.ApplyTheme(menuStrip);
			this.PopulateModules(Data.Modules);
			this.SetLang(this.lang);
			base.FormClosing += delegate(object s, FormClosingEventArgs e)
			{
				Cfg.Lang = this.lang;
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
				if (Cars.Problems.Length > 0) { this.L("Car packs: " + Cars.Problems); }
				this.L(((this.lang == "fi") ? "Varmuuskopiot: " : "Backups: ") + bdir + ((moved > 0) ? ("  (+" + moved + ")") : ""));
				this.flagGb.Left = top.Width - 40;
				this.flagFi.Left = top.Width - 74;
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
		private void SetLang(string l)
		{
			this.lang = l;
			this.flagFi.Image = ((l == "fi") ? this.fiOn : this.fiOff);
			this.flagGb.Image = ((l == "en") ? this.gbOn : this.gbOff);
			this.btnAuto.Text = this.T("auto");
			this.btnConn.Text = ((this.trans != null && this.trans.IsOpen) ? this.T("disc") : this.T("conn"));
			this.lblMod.Text = this.T("module");
			this.btnRead.Text = this.T("read");
			this.btnScan.Text = this.T("scan");
			this.btnWrite.Text = this.T("write");
			this.btnDtcR.Text = this.T("dtcr");
			this.btnDtcC.Text = this.T("dtcc");
			this.btnPin.Text = this.T("pin");
			if (this.menuTools != null)
			{
				this.menuTools.Text = this.T("tools");
			}
			if (this.menuRestore != null)
			{
				this.menuRestore.Text = this.T("restore");
			}
			{
				if (this.menuView != null) { this.menuView.Text = (this.lang == "fi") ? "Varmuuskopion tarkastelu" : "View backup"; }
				if (this.menuProfiles != null) { this.menuProfiles.Text = (this.lang == "fi") ? "Valmiit profiilit (kirjoita kaikki moduulit)" : "Ready profiles (write all modules)"; }
				if (this.menuClassic != null) { this.menuClassic.Text = (this.lang == "fi") ? "Klassinen BSI (2004)..." : "Classic BSI (2004)..."; }
				if (this.menuMapped != null) { this.menuMapped.Text = (this.lang == "fi") ? "Pura mapped-zonet (35-taulu)" : "Build mapped zones (35 table)"; }
				if (this.menuDoors != null) { this.menuDoors.Text = (this.lang == "fi") ? "Liukuovet (MDPLC): live ja testi\u2026" : "Sliding doors (MDPLC): live view and test\u2026"; }
				if (this.menuLocks != null) { this.menuLocks.Text = (this.lang == "fi") ? "Keskuslukitus (BSI): live ja testi\u2026" : "Central locking (BSI): live view and test\u2026"; }
				if (this.menuExport != null) { this.menuExport.Text = (this.lang == "fi") ? "Vie luettu konfiguraatio (.txt)" : "Export read config (.txt)"; }
				if (this.menuSave != null) { this.menuSave.Text = (this.lang == "fi") ? "Tallenna konfiguraatio (.csv backup)" : "Save configuration (.csv backup)"; }
				if (this.menuCompare != null) { this.menuCompare.Text = (this.lang == "fi") ? "Vertaa varmuuskopioita" : "Compare backups"; }
				if (this.menuClone != null) { this.menuClone.Text = (this.lang == "fi") ? "Kloonaa referenssidumpista…" : "Clone from reference dump…"; }
				if (this.menuBackupAll != null) { this.menuBackupAll.Text = (this.lang == "fi") ? "Varmuuskopioi koko auto" : "Full-vehicle backup"; }
				if (this.menuSecured != null) { this.menuSecured.Text = (this.lang == "fi") ? "Suojaus / jäljitettävyys (2901/2104…)" : "Secured / traceability (2901/2104…)"; }
				if (this.menuReset != null) { this.menuReset.Text = (this.lang == "fi") ? "Buuttaa valittu ECU" : "Reboot selected ECU"; }
				if (this.menuSearchAll != null) { this.menuSearchAll.Text = (this.lang == "fi") ? "Hae zoneja kaikista ECU:ista…" : "Search zones across ECUs…"; }
			}
			if ((this.trans == null || !this.trans.IsOpen) && !this.busy)
			{
				this.lblStatus.Text = this.T("noconn");
				this.lblStatus.ForeColor = Theme.Red;
			}
			if (this.lblSearch != null) { this.lblSearch.Text = (this.lang == "fi") ? "Hae:" : "Search:"; }
			this.ShowCarTexts();
			this.UpdateLogBtn();
			this.Render();
		}

		// Token: 0x06000076 RID: 118 RVA: 0x0000687C File Offset: 0x00004A7C
		private void UpdateLogBtn()
		{
			if (this.btnLog != null && this.logPanel != null)
			{
				this.btnLog.Text = (this.logPanel.Visible ? ((this.lang == "fi") ? "Piilota loki" : "Hide log") : ((this.lang == "fi") ? "N\u00e4yt\u00e4 loki" : "Show log"));
			}
			if (this.chkDecoded != null)
			{
				this.chkDecoded.Text = ((this.lang == "fi") ? "Vain selke\u00e4t" : "Decoded only");
			}
		}
		// The word in front of a problem in the log.
		private string Er { get { return (this.lang == "fi") ? "VIRHE" : "ERROR"; } }

		// The word in front of a value that didn't read back as written.
		private string Check { get { return (this.lang == "fi") ? "TARKISTA " : "CHECK "; } }

		private Module securedMod;
		private class ProfOp { public string Zone; public string Set; public int At = -1; public string Val; }
		private class ProfMod { public string Name; public string Tx; public string Rx; public string Key; public string Trace; public List<ProfOp> Ops = new List<ProfOp>(); }

		// Token: 0x04000040 RID: 64
		private ComboBox cbTrans;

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

		// Token: 0x04000051 RID: 81
		private PictureBox flagFi;

		// Token: 0x04000052 RID: 82
		private PictureBox flagGb;

		// Token: 0x04000053 RID: 83
		private PictureBox logo;

		// Token: 0x04000054 RID: 84
		private Bitmap fiOn;

		// Token: 0x04000055 RID: 85
		private Bitmap fiOff;

		// Token: 0x04000056 RID: 86
		private Bitmap gbOn;

		// Token: 0x04000057 RID: 87
		private Bitmap gbOff;

		// Token: 0x04000058 RID: 88
		private ITransport trans;

		// Token: 0x04000059 RID: 89
		private Module curMod;

		// Token: 0x0400005A RID: 90
		private List<ZoneView> views = new List<ZoneView>();

		// Token: 0x0400005B RID: 91
		private List<Module> shown = new List<Module>();

		// Token: 0x0400005C RID: 92
		private string lang = "fi";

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
