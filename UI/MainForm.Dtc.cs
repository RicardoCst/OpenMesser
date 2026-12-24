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

		// DTC count within an already-open session (for auto-verify). -1 on error.
		private int DtcCountInSession()
		{
			try
			{
				bool kwp = this.curMod != null && Module.IsKwp2004(this.curMod.Id);
				string r = this.Tx(kwp ? "17FF00" : "19020C", 1500);
				// No positive answer means "unknown", not "0 fault codes". Otherwise a failed read
				// before the write and a good one after it looked like new faults (or hid them).
				if (Hex.Find((r ?? "").Replace(" ", ""), kwp ? "57" : "5902") < 0) { return -1; }
				if (kwp) { return Cars.Current.ReadFaults(Cars.Current.OfMain(this.curMod), r).List.Count; }
				return this.DtcDecode(r).Count;
			}
			catch { return -1; }
		}

		// Token: 0x06000097 RID: 151 RVA: 0x0000BFB4 File Offset: 0x0000A1B4
		private List<string> DtcDecode(string r)
		{
			List<string> list = new List<string>();
			r = (r ?? "").Replace(" ", "");
			int kwpIdx = Hex.Find(r, "57");
if (Hex.Find(r, "5902") < 0 && kwpIdx >= 0 && r.Length >= kwpIdx + 4)
{
// Some of these modules send two bytes for each code, others three: CarPack works it out from the length.
// Before v10 three was assumed for all, which mixed up the codes of the door module, radio and displays.
CarFaults kwp = Cars.Current.ReadFaults(Cars.Current.OfMain(this.curMod), r);
foreach (CarFault f in kwp.List)
{
	string t;
	if (f.Text.Length == 0 && Data.Dtc != null && (Data.Dtc.TryGetValue(f.Code.Substring(1), out t) || Data.Dtc.TryGetValue(f.Code, out t))) { f.Text = t; }
	list.Add(f.Line());
}
if (kwp.Doubt.Length > 0) { list.Add(kwp.Doubt); }
return list;
}
			// No list is not the same as an empty list.
			if (Hex.Find(r, "5902") < 0) { list.Add(CarPack.NoList(r)); return list; }
			// Units that come from a car pack have their own texts.
			if (this.curMod != null && this.curMod.Car != null && Hex.Find(r, "5902") >= 0)
			{
				CarFaults uds = Cars.Current.ReadUdsFaults(this.curMod.Car, r);
				foreach (CarFault f in uds.List) { list.Add(f.Line()); }
				if (uds.Doubt.Length > 0) { list.Add(uds.Doubt); }
				return list;
			}
			int num = Hex.Find(r, "5902");
			List<string> result;
			if (num < 0)
			{
				result = list;
			}
			else
			{
				string text = r.Substring(num + 4);
				if (text.Length < 2)
				{
					result = list;
				}
				else
				{
					text = text.Substring(2);
					int num2 = 0;
					while (num2 + 8 <= text.Length)
					{
						string text2 = text.Substring(num2, 6);
						string text3 = text.Substring(num2 + 6, 2);
						int num3;
						try
						{
							num3 = Convert.ToInt32(text2.Substring(0, 2), 16);
						}
						catch
						{
							break;
						}
						string text4 = "PCBU"[num3 >> 6 & 3].ToString() + (num3 >> 4 & 3).ToString() + (num3 & 15).ToString("X") + text2.Substring(2, 2);
						string text5;
						if (!Data.Dtc.TryGetValue(text4, out text5))
						{
							text5 = "";
						}
						list.Add(string.Concat(new string[]
						{
							text4,
							(text5 != "") ? ("  " + text5) : "",
							"   [FTB=",
							text2.Substring(4, 2),
							" status=",
							text3,
							"]"
						}));
						num2 += 8;
					}
					result = list;
				}
			}
			return result;
		}
		private void ShowDtc(string title, List<string> items, string raw)
		{
			Form form = new Form
			{
				Text = title,
				Width = 620,
				Height = 440,
				StartPosition = FormStartPosition.CenterParent,
				Font = this.Font,
				BackColor = Theme.Bg,
				ForeColor = Theme.Text
			};
			ListBox listBox = new ListBox
			{
				Dock = DockStyle.Fill,
				Font = Theme.Mono(9.5f),
				BackColor = Theme.Panel,
				ForeColor = Theme.Text,
				BorderStyle = BorderStyle.None
			};
			if (items.Count == 0)
			{
				listBox.Items.Add((this.lang == "fi") ? "Ei vikakoodeja (puhdas)." : "No DTCs (clean).");
			}
			else
			{
				foreach (string item in items)
				{
					listBox.Items.Add(item);
				}
			}
			Panel panel = new Panel
			{
				Dock = DockStyle.Bottom,
				Height = 50,
				BackColor = Theme.Bg
			};
			panel.Controls.Add(new TextBox
			{
				Left = 8,
				Top = 14,
				Width = 585,
				ReadOnly = true,
				Font = Theme.Mono(8f),
				BackColor = Theme.Card,
				ForeColor = Theme.Sub,
				BorderStyle = BorderStyle.FixedSingle,
				Text = "raw: " + raw,
				Anchor = (AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right)
			});
			form.Controls.Add(listBox);
			form.Controls.Add(panel);
			form.ShowDialog(this);
		}

		// Token: 0x06000099 RID: 153 RVA: 0x0000C398 File Offset: 0x0000A598
		private void DoDtc(bool clear)
		{
			if (clear && this.BlockedReadOnly()) { return; }
			if (clear && this.OnlyReads()) { return; }
			if (this.Need())
			{
				try
				{
					if (this.OpenSession())
					{
						string note;
						bool fits = EcuSession.Fit(this.trans, this.curMod, out note);
						if (note.Length > 0) { this.L(note); }
						if (!fits)
						{
							EcuSession.Close(this.trans, this.closeCmd);
							MessageBox.Show(note, this.curMod.Id, MessageBoxButtons.OK, MessageBoxIcon.Information);
							return;
						}
						if (clear)
						{
							string text = this.Tx(((Module.IsKwp2004(this.curMod.Id))) ? "14FF00" : "14FFFFFF", 1500);
							this.L(text.Contains("54") ? "DTC cleared (54)." : ("Clear: " + text));
							Thread.Sleep(300);
						}
						string text2 = ProtocolCore.Ask(this.trans, Module.IsKwp2004(this.curMod.Id) ? "17FF00" : "19020C", null, 1500);
						EcuSession.Close(this.trans, this.closeCmd);
						this.L("DTC (" + this.curMod.Id + "): " + text2);
						this.ShowDtc(((this.lang == "fi") ? "Vikakoodit: " : "DTCs: ") + this.curMod.Id, this.DtcDecode(text2), text2);
					}
					else
					{
						MessageBox.Show((this.lang == "fi") ? "Moduuli ei avannut yhteytt\u00e4, joten sen vikakoodeja ei tiedet\u00e4. Katso loki." : "This unit didn't open a session, so its fault codes aren't known. See the log.", this.curMod.Id, MessageBoxButtons.OK, MessageBoxIcon.Information);
					}
				}
				catch (Exception ex)
				{
					this.L(this.Er + " DTC: " + ex.Message);
				}
			}
		}}
}
