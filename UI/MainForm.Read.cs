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

		// Token: 0x06000081 RID: 129 RVA: 0x0000842C File Offset: 0x0000662C
		private bool Need()
		{
			bool result;
			if (this.busy)
			{
				result = false;
			}
			else if (this.trans == null || !this.trans.IsOpen)
			{
				MessageBox.Show((this.lang == "fi") ? "Ei yhteytt\u00e4." : "Not connected.");
				result = false;
			}
			else if (this.curMod == null)
			{
				MessageBox.Show((this.lang == "fi") ? "Valitse moduuli." : "Select module.");
				result = false;
			}
			else
			{
				result = true;
			}
			return result;
		}

		// Token: 0x06000082 RID: 130 RVA: 0x000084D4 File Offset: 0x000066D4
		private string Tx(string cmd, int ms)
		{
			return this.trans.Send(cmd, null, ms);
		}

		// Token: 0x06000083 RID: 131 RVA: 0x000084F4 File Offset: 0x000066F4
		private string closeCmd;

		private bool OpenSession()
		{
			string answer;
			this.closeCmd = EcuSession.Open(this.trans, this.curMod, 1200, out answer);
			if (this.closeCmd == null) { this.L(this.Er + " " + this.curMod.Id + " -> " + answer); }
			return this.closeCmd != null;
		}

		// Token: 0x06000084 RID: 132 RVA: 0x00008560 File Offset: 0x00006760
		private int Idx(Field f)
		{
			return f.ByteStart + this.curMod.ByteOffset;
		}

		// Token: 0x06000085 RID: 133 RVA: 0x00008584 File Offset: 0x00006784
		private string ReadZone(string zone, int ms)
		{
			return ProtocolCore.ReadZone(this.trans, zone, ms);
		}

		// Token: 0x06000086 RID: 134 RVA: 0x00008A1C File Offset: 0x00006C1C
		private void DoReadAll()
		{
			if (this.Need())
			{
				this.busy = true;
				this.SetButtons(false);
				Module mod = this.curMod;
				new Thread(delegate()
				{
					List<ZoneView> list = new List<ZoneView>();
					string note = "";
					try
					{
						string answer;
						string close = EcuSession.Open(this.trans, mod, 1200, out answer);
						if (close == null)
						{
							this.L(this.Er + " " + mod.Id + ": " + ((answer.Length > 0) ? answer : ((this.lang == "fi") ? "ei vastaa" : "no answer")) + ".");
						}
						else if (!EcuSession.Fit(this.trans, mod, out note))
						{
							EcuSession.Close(this.trans, close);
						}
						else
						{
							int num = 0;
							bool deeper = false;
							foreach (Zone zone in mod.Zones)
							{
								num++;
								this.Status(string.Concat(new object[]
								{
									(this.lang == "fi") ? "Luetaan " : "Reading ",
									num,
									"/",
									mod.Zones.Count,
									"  ",
									zone.Id
								}));
								ZoneView zoneView = this.ReadInto(zone, 700);
								// Opened with 81: measurements may need a diagnostic session on top. Tried once.
								if (zoneView == null && close == "82" && !deeper && mod.Asked != null && mod.Asked.Moves(zone.Id))
								{
									deeper = true;
									if (Hex.Find(this.trans.Send("10C0", null, 500), "50C0") >= 0) { close = "1081"; zoneView = this.ReadInto(zone, 700); }
								}
								if (zoneView != null)
								{
									list.Add(zoneView);
								}
							}
							this.securedIds = new List<string>(); this.securedMod = null;
							try
							{
								if (!Module.IsKwp2004(mod.Id))
								{
									string sec = this.ReadZone("2104", 1500);
									if (sec != null) { this.securedIds = this.SecuredIdsFromHex(sec); this.securedMod = mod; this.L((this.lang == "fi") ? ("Suojattuja zoneja (2104): " + this.securedIds.Count) : ("Secured zones (2104): " + this.securedIds.Count)); }
								}
							}
							catch { }
							EcuSession.Close(this.trans, close);
						}
					}
					catch (Exception ex)
					{
						this.L(this.Er + " read all: " + ex.Message);
					}
					this.BeginInvoke(new Action(delegate()
					{
						this.views = list;
						this.DoorsAfterRead(mod, list);
						this.Render();
						this.btnWrite.Enabled = (this.views.Count > 0 && mod.Car == null);
						if (note.Length > 0) { this.L(note); }
						this.busy = false;
						this.SetButtons(true);
						this.lblStatus.Text = ((this.trans != null && this.trans.IsOpen) ? (this.T("connto") + this.ConnTarget()) : this.T("noconn"));
						this.lblStatus.ForeColor = ((this.trans != null && this.trans.IsOpen) ? Theme.Green : Theme.Red);
						this.L(string.Concat(new object[]
						{
							(this.lang == "fi") ? "Luettu kaikki: " : "Read all: ",
							list.Count,
							"/",
							mod.Zones.Count,
							(this.lang == "fi") ? " zonea." : " zones."
						}));
					}));
				})
				{
					IsBackground = true
				}.Start();
			}
		}

		// Token: 0x06000087 RID: 135 RVA: 0x00008F98 File Offset: 0x00007198
		private void DoScan()
		{
			if (this.Need())
			{
				this.busy = true;
				this.SetButtons(false);
				Module mod = this.curMod;
				new Thread(delegate()
				{
					List<ZoneView> list = new List<ZoneView>();
					string note = "";
					try
					{
						string answer;
						string close = EcuSession.Open(this.trans, mod, 1200, out answer);
						if (close == null)
						{
							this.L(this.Er + " " + mod.Id + ": " + ((answer.Length > 0) ? answer : ((this.lang == "fi") ? "ei vastaa" : "no answer")) + ".");
						}
						else if (!EcuSession.Fit(this.trans, mod, out note))
						{
							EcuSession.Close(this.trans, close);
						}
						else
						{
							bool isKwpScan = Module.IsKwp2004(mod.Id); int[] array = isKwpScan ? new int[] { 0x80 } : new int[] { 8448, 8704, 8960 }; int stepCount = isKwpScan ? 128 : 256;
							int num = array.Length * stepCount;
							int num2 = 0;
							foreach (int num3 in array)
							{
								for (int j = 0; j < stepCount; j++)
								{
									num2++;
									string zid = isKwpScan ? (num3 + j).ToString("X2") : (num3 + j).ToString("X4");
									if (num2 % 16 == 0)
									{
										this.Status(string.Concat(new object[]
										{
											(this.lang == "fi") ? "Skannataan " : "Scanning ",
											num2,
											"/",
											num,
											"  ",
											zid
										}));
									}
									string text = this.ReadZone(zid, 500);
									if (text != null)
									{
										Zone zone = mod.Zones.FirstOrDefault((Zone zz) => zz.Id == zid);
										if (zone == null)
										{
											zone = new Zone
											{
												Id = zid,
												Name = "(discovered)"
											};
										}
										list.Add(new ZoneView
										{
											Zone = zone,
											OrigHex = text,
											Bytes = Hex.ToBytes(text)
										});
									}
								}
							}
							EcuSession.Close(this.trans, close);
						}
					}
					catch (Exception ex)
					{
						this.L(this.Er + " scan: " + ex.Message);
					}
					this.BeginInvoke(new Action(delegate()
					{
						this.views = list;
						this.Render();
						this.btnWrite.Enabled = (this.views.Count > 0 && mod.Car == null);
						if (note.Length > 0) { this.L(note); }
						this.busy = false;
						this.SetButtons(true);
						this.lblStatus.Text = ((this.trans != null && this.trans.IsOpen) ? (this.T("connto") + this.ConnTarget()) : this.T("noconn"));
						this.lblStatus.ForeColor = ((this.trans != null && this.trans.IsOpen) ? Theme.Green : Theme.Red);
						this.L(((this.lang == "fi") ? "Skannaus valmis: " : "Scan done: ") + list.Count + ((this.lang == "fi") ? " zonea l\u00f6ytyi." : " zones found."));
					}));
				})
				{
					IsBackground = true
				}.Start();
			}
		}

		// Token: 0x06000088 RID: 136 RVA: 0x00008FFC File Offset: 0x000071FC
		private ZoneView ReadInto(Zone z, int ms)
		{
			string text = this.ReadZone(z.Id, ms);
			ZoneView result;
			if (text == null)
			{
				result = null;
			}
			else
			{
				result = new ZoneView
				{
					Zone = z,
					OrigHex = text,
					Bytes = Hex.ToBytes(text)
				};
			}
			return result;
		}

		// Token: 0x06000089 RID: 137 RVA: 0x00009068 File Offset: 0x00007268
		private void SetButtons(bool en)
		{
			if (base.InvokeRequired)
			{
				base.BeginInvoke(new Action(delegate()
				{
					this.SetButtons(en);
				}));
			}
			else
			{
				this.btnRead.Enabled = en;
				this.btnScan.Enabled = en;
				this.btnFull.Enabled = en;
				this.lblCar.Enabled = en;
				this.btnDtcR.Enabled = en;
				this.btnDtcC.Enabled = en;
				this.btnConn.Enabled = en;
				this.cbModule.Enabled = en;
				this.cbTrans.Enabled = en;
				// Tools actions also talk to the car; starting one while another job runs mixed
				// two conversations on the same cable.
				if (this.menuTools != null)
				{
					this.menuTools.Enabled = en;
				}
				if (this.menuRestore != null)
				{
					this.menuRestore.Enabled = en;
				}
			}
		}

		// Token: 0x0600008A RID: 138 RVA: 0x00009174 File Offset: 0x00007374
		private void Status(string s)
		{
			if (base.InvokeRequired)
			{
				base.BeginInvoke(new Action(delegate()
				{
					this.Status(s);
				}));
			}
			else
			{
				this.lblStatus.Text = s;
				this.lblStatus.ForeColor = Theme.Cyan;
			}
		}}
}
