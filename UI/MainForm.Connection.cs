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
	internal partial class MainForm
	{

		// Token: 0x06000078 RID: 120 RVA: 0x00007454 File Offset: 0x00005654
		private void L(string s)
		{
			if (this.txtLog.IsDisposed)
			{
				return;
			}
			if (this.txtLog.InvokeRequired)
			{
				// A worker can still log while the window closes; don't crash it for that.
				try
				{
					this.txtLog.BeginInvoke(new Action(delegate()
					{
						this.L(s);
					}));
				}
				catch (InvalidOperationException)
				{
				}
			}
			else
			{
				// Keep the log box bounded: a long session (scans, keep-alive traffic) made every
				// append slower. The oldest half is dropped.
				if (this.txtLog.TextLength > 400000)
				{
					string keep = this.txtLog.Text.Substring(this.txtLog.TextLength - 200000);
					int nl = keep.IndexOf('\n');
					this.txtLog.Text = (nl >= 0) ? keep.Substring(nl + 1) : keep;
				}
				this.txtLog.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + s + "\r\n");
			}
		}

		// Token: 0x06000079 RID: 121 RVA: 0x000074F4 File Offset: 0x000056F4
		private void RefreshPorts()
		{
			this.cbPort.Items.Clear();
			if (this.J2534Sel())
			{
				try
				{
					foreach (string e in J2534Transport.PortEntries()) { this.cbPort.Items.Add(e); }
				}
				catch (Exception ex) { this.L("J2534 registry: " + ex.Message); }
				if (this.cbPort.Items.Count > 0) { this.cbPort.SelectedIndex = 0; }
				else { this.L((this.lang == "fi") ? "J2534: yht\u00e4\u00e4n J2534-ajuria ei l\u00f6ytynyt (PassThruSupport.04.04)." : "J2534: no J2534 driver found in the registry (PassThruSupport.04.04). Install the adapter's driver first."); }
				return;
			}
			foreach (string item in from x in Plat.PortNames()
			orderby x
			select x)
			{
				this.cbPort.Items.Add(item);
			}
			if (this.cbPort.Items.Contains("COM7"))
			{
				this.cbPort.SelectedItem = "COM7";
			}
			else if (this.cbPort.Items.Count > 0)
			{
				this.cbPort.SelectedIndex = 0;
			}
		}

		// Token: 0x0600007A RID: 122 RVA: 0x000075E4 File Offset: 0x000057E4
		private void AutoDetect()
		{
			this.RefreshPorts();
			string text = null;
			string text2 = null;
			if (Plat.IsUnix)
			{
				foreach (string dev in Plat.PortNames())
				{
					string info = Plat.UsbInfo(dev);
					this.L("Port " + dev + (info.Length > 0 ? ("  (" + info + ")") : ""));
					if (text == null && Plat.LooksLikeArduino(info))
					{
						text = dev;
						text2 = info;
					}
				}
			}
			else try
			{
				using (ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
				{
					foreach (ManagementBaseObject managementBaseObject in managementObjectSearcher.Get())
					{
						ManagementObject managementObject = (ManagementObject)managementBaseObject;
						string text3 = (managementObject["Name"] ?? "").ToString();
						int num = text3.LastIndexOf("(COM");
						if (num >= 0)
						{
							int num2 = text3.IndexOf(')', num);
							string text4 = text3.Substring(num + 1, num2 - num - 1);
							if (text3.IndexOf("Arduino", StringComparison.OrdinalIgnoreCase) >= 0 || text3.IndexOf("CH340", StringComparison.OrdinalIgnoreCase) >= 0 || text3.IndexOf("FTDI", StringComparison.OrdinalIgnoreCase) >= 0 || text3.IndexOf("USB Serial", StringComparison.OrdinalIgnoreCase) >= 0 || text3.IndexOf("USB-SERIAL", StringComparison.OrdinalIgnoreCase) >= 0)
							{
								text = text4;
								text2 = text3;
								break;
							}
						}
					}
				}
			}
			catch (Exception ex)
			{
				this.L("Autodetect WMI: " + ex.Message);
			}
			if (text == null)
			{
				string[] portNames = Plat.PortNames();
				if (portNames.Length == 1)
				{
					text = portNames[0];
					text2 = (this.lang == "fi") ? "ainoa portti" : "the only port";
				}
			}
			if (text != null)
			{
				if (!this.cbPort.Items.Contains(text))
				{
					this.cbPort.Items.Add(text);
				}
				this.cbPort.SelectedItem = text;
				this.L(string.Concat(new string[]
				{
					"Autodetect: ",
					text,
					"  (",
					text2,
					")"
				}));
			}
			else
			{
				this.L((this.lang == "fi") ? "Autodetect: ei l\u00f6ytynyt Arduinoa." : "Autodetect: no Arduino found.");
			}
		}

		// Token: 0x0600007B RID: 123 RVA: 0x00007870 File Offset: 0x00005A70
		private void Connect()
		{
			try
			{
				if (this.trans != null && this.trans.IsOpen)
				{
					this.trans.Close();
					this.trans = null;
					this.EndSession();
					this.vin = "";
					this.kwpBsi = false;
					this.lblStatus.Text = this.T("noconn");
					this.lblStatus.ForeColor = Theme.Red;
					this.btnConn.Text = this.T("conn");
					this.PopulateModules(Data.Modules);
				}
				else if (this.Demo())
				{
					this.trans = new DemoTransport
					{
						Log = new Action<string>(this.L)
					};
					this.trans.Open(null);
					this.lblStatus.Text = this.T("connto") + "Demo";
					this.lblStatus.ForeColor = Theme.Amber;
					this.btnConn.Text = this.T("disc");
					this.DemoSession();
					this.PopulateModules(Data.Modules);
					this.L((this.lang == "fi") ? ("Demo: kaikki " + Data.Modules.Count + " ECU:ta ja zonet selattavissa ilman autoa (dummy-data).") : ("Demo: all " + Data.Modules.Count + " ECUs and zones browsable without a car (dummy data)."));
				}
				else if (this.J2534Sel())
				{
					if (this.cbPort.SelectedItem == null)
					{
						MessageBox.Show((this.lang == "fi") ? "J2534-laitetta ei l\u00f6ytynyt. Asenna adapterin ajuri." : "No J2534 device found. Install the adapter's driver, then pick it in the list.");
						return;
					}
					J2534Transport jt = new J2534Transport
					{
						Log = new Action<string>(this.L)
					};
					string err = jt.Open(this.cbPort.SelectedItem.ToString());
					if (err != "")
					{
						this.trans = null;
						MessageBox.Show(((this.lang == "fi") ? "Yhteysvirhe: " : "Connection error: ") + err);
						this.lblStatus.Text = this.T("noconn");
						this.lblStatus.ForeColor = Theme.Red;
					}
					else
					{
						this.trans = jt;
						this.lblStatus.Text = this.T("connto") + this.ConnTarget();
						this.lblStatus.ForeColor = Theme.Amber;
						this.btnConn.Text = this.T("disc");
						Recorder.Start(Session.Folder, this.ConnTarget(), false);
						this.DetectEcus();
					}
				}
				else
				{
					string text;
					if (this.cbPort.SelectedItem == null)
					{
						MessageBox.Show((this.lang == "fi") ? "Valitse sarjaportti." : "Select a serial port.");
						return;
					}
					ArduinoTransport arduinoTransport = new ArduinoTransport
					{
						Log = new Action<string>(this.L)
					};
					text = arduinoTransport.Open(this.cbPort.SelectedItem.ToString());
					this.trans = arduinoTransport;
					if (text != "")
					{
						this.trans = null;
						MessageBox.Show(((this.lang == "fi") ? "Yhteysvirhe: " : "Connection error: ") + text);
						this.lblStatus.Text = this.T("noconn");
						this.lblStatus.ForeColor = Theme.Red;
					}
					else
					{
						this.lblStatus.Text = this.T("connto") + this.cbPort.SelectedItem.ToString();
						this.lblStatus.ForeColor = Theme.Green;
						this.btnConn.Text = this.T("disc");
						Recorder.Start(Session.Folder, this.ConnTarget(), false);
						this.DetectEcus();
					}
				}
			}
			catch (Exception ex)
			{
				this.trans = null;
				MessageBox.Show(((this.lang == "fi") ? "Yhteysvirhe: " : "Connection error: ") + ex.Message);
			}
		}

		// Token: 0x0600007C RID: 124 RVA: 0x00007C44 File Offset: 0x00005E44
		// The connected car has a 2004-generation (KWP2000) BSI.
		private bool kwpBsi;

		private string ConnTarget()
		{
			J2534Transport j = this.trans as J2534Transport;
			if (j != null) { return "J2534 (read-only, " + j.PinsInUse + ")"; }
			ReplayTransport r = this.trans as ReplayTransport;
			if (r != null) { return "a recording of " + r.Session.Started.ToString("yyyy-MM-dd HH:mm"); }
			return (this.trans is DemoTransport) ? "Demo" : Convert.ToString(this.cbPort.SelectedItem);
		}

		// Token: 0x0600007D RID: 125 RVA: 0x00007D20 File Offset: 0x00005F20
		private static string AsciiOf(byte[] b)
		{
			StringBuilder stringBuilder = new StringBuilder();
			foreach (byte b2 in b)
			{
				if (b2 >= 32 && b2 < 127)
				{
					stringBuilder.Append((char)b2);
				}
			}
			return stringBuilder.ToString().Trim();
		}

		// Token: 0x0600007E RID: 126 RVA: 0x00007D84 File Offset: 0x00005F84
		private void SelectModule()
		{
			if (this.cbModule.SelectedIndex >= 0 && this.cbModule.SelectedIndex < this.shown.Count)
			{
				this.curMod = this.shown[this.cbModule.SelectedIndex];
				this.views.Clear();
				this.Render();
				this.btnWrite.Enabled = false;
			}
		}

		// Token: 0x0600007F RID: 127 RVA: 0x00007E00 File Offset: 0x00006000
		private void PopulateModules(List<Module> mods)
		{
			this.shown = (mods ?? new List<Module>());
			this.cbModule.Items.Clear();
			foreach (Module module in this.shown)
			{
				this.cbModule.Items.Add(module.Id + " \u2014 " + module.Name);
			}
			if (this.cbModule.Items.Count > 0)
			{
				this.cbModule.SelectedIndex = 0;
			}
			else
			{
				this.curMod = null;
				this.views.Clear();
				this.Render();
				this.btnWrite.Enabled = false;
			}
		}

		// Token: 0x06000080 RID: 128 RVA: 0x000083AC File Offset: 0x000065AC
		private void DetectEcus()
		{
			if (this.trans != null && this.trans.IsOpen)
			{
				this.busy = true;
				this.SetButtons(false);
				ITransport tr = this.trans;
				new Thread(delegate()
				{
					this.Status((this.lang == "fi") ? "Tunnistetaan auto" : "Finding out which car this is");
					this.Recognise(tr);
					List<Module> all = Data.Modules;
					List<Module> present = new List<Module>();
					List<VinPair> vinMiss = new List<VinPair>();
					EcuProbe probe = new EcuProbe(tr);
					int num = 0;
					foreach (Module module in all)
					{
						num++;
						// A newer car (its BSI speaks UDS) has none of the modules of a one-file pack for a 2004 car.
						if (module.Car != null && module.Asked.Home != null && !module.Asked.SpeaksUds && all.Any((Module b) => b.Id == "BSI" && probe.Present(b))) { continue; }
						this.Status(string.Concat(new object[]
						{
							(this.lang == "fi") ? "Haetaan ECU " : "Probing ECU ",
							num,
							"/",
							all.Count,
							"  ",
							module.Id
						}));
						probe.Ask(module);
					}
					present.AddRange(all.Where((Module m) => probe.Present(m)));
					try
					{
						if (this.IsValidVin(this.vin))
						{
							Dictionary<string, VinPair> seen = new Dictionary<string, VinPair>();
							foreach (Module module2 in present)
							{
								if (!this.IsInfotainment(module2))
								{
									continue;
								}
								string pk = module2.Tx + ":" + module2.Rx;
								VinPair vp;
								if (!seen.TryGetValue(pk, out vp))
								{
									string mv = this.ReadVinFrom(tr, module2.Tx, module2.Rx);
									vp = new VinPair
									{
										Tx = module2.Tx,
										Rx = module2.Rx,
										Mod = module2,
										ModVin = mv,
										Label = module2.Id + " (" + module2.Name + ")"
									};
									seen[pk] = vp;
									if (mv != null && !string.Equals(mv, this.vin, StringComparison.OrdinalIgnoreCase))
									{
										vinMiss.Add(vp);
									}
								}
								if (!string.IsNullOrEmpty(module2.Key) && !vp.Keys.Contains(module2.Key.ToUpper()))
								{
									vp.Keys.Add(module2.Key.ToUpper());
								}
							}
						}
					}
					catch
					{
					}
					try
					{
						tr.Send("1001", null, 200);
					}
					catch
					{
					}
					this.BeginInvoke(new Action(delegate()
					{
						if (present.Any((Module m) => m.Id == "BSI2004")) { this.kwpBsi = true; }
						this.busy = false;
						this.SetButtons(true);
						this.ShowCarTexts();
						if (present.Count == 0)
						{
							this.PopulateModules(all);
							this.L((this.lang == "fi") ? "Ei tunnistettu ECU:ja v\u00e4yl\u00e4lt\u00e4 - n\u00e4ytet\u00e4\u00e4n kaikki." : "No ECUs detected on the bus - showing all.");
						}
						else
						{
							this.PopulateModules(present);
							this.L(((this.lang == "fi") ? "L\u00f6ytyi " : "Found ") + present.Count + ((this.lang == "fi") ? " ohjainlaitetta v\u00e4yl\u00e4lt\u00e4." : " ECUs on the bus."));
						}
						this.lblStatus.Text = ((this.trans != null && this.trans.IsOpen) ? (this.T("connto") + this.ConnTarget()) : this.T("noconn"));
						this.lblStatus.ForeColor = ((this.trans != null && this.trans.IsOpen) ? Theme.Green : Theme.Red);
						if (vinMiss.Count > 0)
						{
							List<VinPair> confirmed = new List<VinPair>();
							foreach (VinPair vp2 in vinMiss)
							{
								string msg = (this.lang == "fi") ? (vp2.Label + "\n\nTallennettu VIN:  " + vp2.ModVin + "\nAuton VIN:          " + this.vin + "\n\nVIN ei t\u00e4sm\u00e4\u00e4. Paritetaanko t\u00e4m\u00e4 yksikk\u00f6 t\u00e4h\u00e4n autoon\n(kirjoitetaan auton VIN yksik\u00f6n F190-zoneen)?") : (vp2.Label + "\n\nStored VIN:  " + vp2.ModVin + "\nCar VIN:      " + this.vin + "\n\nVIN mismatch. Pair this unit to this car\n(write the car VIN to the unit's F190 zone)?");
								if (vp2.Keys.Count == 0)
								{
									MessageBox.Show(msg + ((this.lang == "fi") ? "\n\n(Ei kirjoitusavainta t\u00e4lle yksik\u00f6lle - paritus ei ole mahdollista.)" : "\n\n(No write key for this unit - pairing is not possible.)"), (this.lang == "fi") ? "VIN ei t\u00e4sm\u00e4\u00e4" : "VIN mismatch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
								}
								else if (MessageBox.Show(msg, (this.lang == "fi") ? "VIN-paritus" : "VIN pairing", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
								{
									confirmed.Add(vp2);
								}
							}
							if (confirmed.Count > 0)
							{
								this.PairVinBatch(confirmed);
							}
						}
					}));
				})
				{
					IsBackground = true
				}.Start();
			}
		}

		// True for infotainment / radio units that carry a VIN (NAC, RCC, IVI, RD4/RD4.5, SMEG...).
		private bool IsInfotainment(Module m)
		{
			// The 2004-era units keep no VIN to compare here, and can't be written.
			if (m.Car != null) { return false; }
			string text = (m.Id ?? "").ToUpper();
			string text2 = (m.Name ?? "").ToUpper();
			return text.Contains("RCC") || text.Contains("NAC") || text.Contains("TELEMAT") || text.Contains("AUTORADIO") || text.Contains("RADIO") || text.Contains("SMEG") || text.Contains("RNEG") || text.Contains("IVI") || text2.Contains("INFOTAINMENT") || text2.Contains("RADIO");
		}

		private bool IsValidVin(string v)
		{
			if (string.IsNullOrEmpty(v) || v.Length != 17)
			{
				return false;
			}
			foreach (char c in v)
			{
				if (!char.IsLetterOrDigit(c))
				{
					return false;
				}
			}
			return true;
		}

		private static string AsciiToHex(string s)
		{
			StringBuilder stringBuilder = new StringBuilder();
			foreach (char c in s)
			{
				stringBuilder.Append(((int)c & 255).ToString("X2"));
			}
			return stringBuilder.ToString();
		}

		// Read VIN (22F190) from a given tx:rx pair, as ASCII. null if no answer.
		private string ReadVinFrom(ITransport tr, string tx, string rx)
		{
			string result;
			try
			{
				tr.SelectEcu(tx, rx);
				string text = tr.Send("22F190", null, 900);
				int num = text.IndexOf("62F190"); if (num < 0) { text = this.trans.Send("21B0", new string[] { "61B0", "7F21" }, 900); num = text.IndexOf("61B0"); if (num >= 0) { text = "62F190" + text.Substring(num + 4); num = 0; } }
				if (num < 0)
				{
					result = null;
				}
				else
				{
					string text2 = MainForm.AsciiOf(Hex.ToBytes(text.Substring(num + 6)));
					result = ((text2.Length < 11) ? null : text2);
				}
			}
			catch
			{
				result = null;
			}
			return result;
		}

		// Raw F190 data hex (after 62F190) from the currently selected ECU. null if no answer.
		private string RawF190(ITransport tr)
		{
			string text = tr.Send("22F190", null, 900);
			int num = text.IndexOf("62F190"); if (num < 0) { text = this.trans.Send("21B0", new string[] { "61B0", "7F21" }, 900); num = text.IndexOf("61B0"); if (num >= 0) { text = "62F190" + text.Substring(num + 4); num = 0; } }
			if (num < 0)
			{
				return null;
			}
			return text.Substring(num + 6);
		}

		// Pair one or more infotainment units to this car by writing the car VIN into F190.
		private void PairVinBatch(List<VinPair> items)
		{
			if (this.BlockedReadOnly()) { return; }
			this.busy = true;
			this.SetButtons(false);
			ITransport tr = this.trans;
			string carVin = this.vin;
			string vinHex = MainForm.AsciiToHex(carVin);
			new Thread(delegate()
			{
				int num = 0;
				foreach (VinPair vinPair in items)
				{
					try
					{
						tr.SelectEcu(vinPair.Tx, vinPair.Rx);
						try
						{
							string text = this.RawF190(tr);
							if (text != null)
							{
								List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
								list.Add(new KeyValuePair<string, string>("F190", text));
								string str = this.SaveBackupRows(vinPair.Mod, list);
								this.L(((this.lang == "fi") ? "Varmuuskopio (F190): " : "Backup (F190): ") + str);
							}
						}
						catch (Exception ex)
						{
							this.L("WARN backup: " + ex.Message);
						}
						if (!tr.Send("1003", null, 1200).Contains("5003"))
						{
							this.L((this.lang == "fi") ? (this.Er + " 1003 (" + vinPair.Label + ").") : ("ERROR 1003 (" + vinPair.Label + ")."));
						}
						else
						{
							bool flag = false;
							foreach (string text2 in vinPair.Keys)
							{
								string text3 = tr.Send("2703", null, 900);
								int num2 = text3.IndexOf("6703");
								if (num2 >= 0)
								{
									byte[] chg = Hex.ToBytes(text3.Substring(num2 + 4, 8));
									string str2 = Sk.Key(text2, chg);
									if (tr.Send("2704" + str2, null, 900).Contains("6704"))
									{
										flag = true;
										this.L("Unlock OK (key " + text2 + ").");
										break;
									}
								}
							}
							if (!flag)
							{
								tr.Send("1001", null, 300);
								this.L((this.lang == "fi") ? (this.Er + ": avausta ei saatu - v\u00e4\u00e4r\u00e4 avain? (" + vinPair.Label + ").") : ("ERROR: unlock failed - wrong key? (" + vinPair.Label + ")."));
							}
							else
							{
								string text4 = tr.Send("2EF190" + vinHex, null, 2500);
								if (!text4.Contains("6EF190"))
								{
									this.L(this.Er + " F190: " + text4);
									tr.Send("1001", null, 300);
								}
								else
								{
									string text5 = this.RawF190(tr);
									tr.Send("1001", null, 300);
									if (text5 != null && text5.Length >= vinHex.Length && text5.Substring(0, vinHex.Length).Equals(vinHex, StringComparison.OrdinalIgnoreCase))
									{
										num++;
										this.L((this.lang == "fi") ? ("VIN paritettu: " + vinPair.Label + " -> " + carVin) : ("VIN paired: " + vinPair.Label + " -> " + carVin));
									}
									else
									{
										this.L((this.lang == "fi") ? ("TARKISTA VIN (" + vinPair.Label + "): " + text5) : ("CHECK VIN (" + vinPair.Label + "): " + text5));
									}
								}
							}
						}
					}
					catch (Exception ex2)
					{
						try
						{
							tr.Send("1001", null, 300);
						}
						catch
						{
						}
						this.L(this.Er + " pair: " + ex2.Message);
					}
				}
				int done = num;
				int total = items.Count;
				this.BeginInvoke(new Action(delegate()
				{
					this.busy = false;
					this.SetButtons(true);
					MessageBox.Show((this.lang == "fi") ? ("VIN paritettu " + done + "/" + total + " yksikk\u00f6\u00f6n.") : ("VIN paired to " + done + "/" + total + " unit(s)."), (this.lang == "fi") ? "Valmis" : "Done");
				}));
			})
			{
				IsBackground = true
			}.Start();
		}}
}
