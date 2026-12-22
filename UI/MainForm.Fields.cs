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

		// Token: 0x0600008B RID: 139 RVA: 0x000092A8 File Offset: 0x000074A8
		private Control BuildControl(ZoneView v, Field f, int left, int width)
		{
			if (f.Car != null)
			{
				string shown = f.Car.Text(f.Car.Cut(v.Bytes, null));
				return new TextBox { Left = left, Top = 5, Width = width, Text = shown, Tag = shown.Trim(), ReadOnly = true, BackColor = Theme.Input, ForeColor = Theme.Cyan, BorderStyle = BorderStyle.FixedSingle };
			}
			int num = Convert.ToInt32(f.Mask, 16);
			int num2 = f.ByteStart + this.curMod.ByteOffset;
			int num3 = (int)v.Bytes[num2] & num;
			Control control;
			if (f.Type == "enum" && f.Options.Count >= 2)
			{
				if (f.Options.Count == 2)
				{
					CheckBox ck = new CheckBox
					{
						Top = 3,
						Width = width,
						Height = 26,
						Appearance = Appearance.Button,
						TextAlign = ContentAlignment.MiddleCenter,
						FlatStyle = FlatStyle.Flat,
						Cursor = Cursors.Hand
					};
					ck.FlatAppearance.BorderColor = Theme.Border;
					int num4 = Convert.ToInt32(f.Options[1].Val, 16) & num;
					ck.Checked = (num3 == num4);
					Field fc = f;
					Action paint = delegate()
					{
						ck.Text = (ck.Checked ? fc.Options[1] : fc.Options[0]).L(this.lang);
						ck.BackColor = (ck.Checked ? Theme.Green : Theme.Input);
						ck.ForeColor = (ck.Checked ? Color.Black : Theme.Text);
					};
					paint();
					ck.CheckedChanged += delegate(object s, EventArgs e)
					{
						paint();
					};
					Theme.Round(ck, 6);
					control = ck;
				}
				else
				{
					ComboBox comboBox = new ComboBox
					{
						Top = 4,
						Width = width,
						DropDownStyle = ComboBoxStyle.DropDownList,
						FlatStyle = FlatStyle.Flat,
						BackColor = Theme.Input,
						ForeColor = Theme.Text
					};
					int selectedIndex = 0;
					for (int i = 0; i < f.Options.Count; i++)
					{
						comboBox.Items.Add(f.Options[i].L(this.lang));
						if ((Convert.ToInt32(f.Options[i].Val, 16) & num) == num3)
						{
							selectedIndex = i;
						}
					}
					comboBox.SelectedIndex = selectedIndex;
					control = comboBox;
				}
			}
			else
			{
				control = new TextBox
				{
					Top = 5,
					Width = Math.Min(width, 140),
					Font = Theme.Mono(9.5f),
					Text = num3.ToString("X2"),
					BackColor = Theme.Input,
					ForeColor = Theme.Cyan,
					BorderStyle = BorderStyle.FixedSingle
				};
			}
			// Record the control's initial state so BuildNewHex can tell a user edit from an
			// unchanged field. This prevents enum values that are not in the options list
			// (e.g. 2468 traction-chain type = 02 with only 00/01 defined) from being silently
			// rewritten to option 0 and dragged into the write set.
			if (control is CheckBox) { control.Tag = ((CheckBox)control).Checked; }
			else if (control is ComboBox) { control.Tag = ((ComboBox)control).SelectedIndex; }
			else if (control is TextBox) { control.Tag = ((TextBox)control).Text.Trim(); }
			FieldEdits.Show(v, f, control);
			control.Left = left;
			return control;
		}

		// Token: 0x0600008C RID: 140 RVA: 0x00009588 File Offset: 0x00007788
		private Panel NewRow()
		{
			return new Panel
			{
				Width = 1040,
				Height = 34,
				Margin = new Padding(2, 1, 2, 3),
				BackColor = Theme.Card
			};
		}

		// Token: 0x0600008D RID: 141 RVA: 0x00009614 File Offset: 0x00007814
		private void Render()
		{
			if (this.pnlFields != null)
			{
				// Keep unwritten changes before their controls are thrown away.
				foreach (ZoneView pv in this.views) { FieldEdits.Capture(pv); }
				this.pnlFields.BeginUpdate();
				this.pnlFields.SuspendLayout();
				// Controls.Clear() only detaches the old rows; their window handles stay alive until
				// disposed. A big BSI renders thousands of controls, so re-rendering a few times
				// without disposing could run Windows out of handles ("Error creating window handle").
				this.fieldTips.RemoveAll();
				Control[] oldRows = new Control[this.pnlFields.Controls.Count];
				this.pnlFields.Controls.CopyTo(oldRows, 0);
				this.pnlFields.Controls.Clear();
				foreach (Control oldRow in oldRows) { oldRow.Dispose(); }
				if (this.views == null || this.views.Count == 0)
				{
					bool fi = this.lang == "fi";
					Label intro1 = new Label
					{
						AutoSize = false,
						Width = 1040,
						Height = 40,
						Margin = new Padding(2, 12, 2, 0),
						Padding = new Padding(16, 9, 0, 0),
						BackColor = Theme.Card,
						ForeColor = Theme.Cyan,
						Font = new Font(FontFamily.GenericSansSerif, 13f, FontStyle.Bold),
						Text = fi ? "OpenMesser \u2013 n\u00e4in se toimii" : "OpenMesser \u2013 how it works"
					};
					Label intro2 = new Label
					{
						AutoSize = false,
						Width = 1040,
						Height = 340,
						Margin = new Padding(2, 0, 2, 12),
						Padding = new Padding(18, 8, 14, 12),
						BackColor = Theme.Card,
						ForeColor = Theme.Text,
						Font = new Font(FontFamily.GenericSansSerif, 10f, FontStyle.Regular),
						Text = this.IntroText(fi)
					};
					this.pnlFields.Controls.Add(intro1);
					this.pnlFields.Controls.Add(intro2);
				}
				string text = this.HintFor(this.curMod);
				if (text != null)
				{
					Label label = new Label
					{
						AutoSize = false,
						Width = 1040,
						Height = 36,
						Margin = new Padding(2, 4, 2, 4),
						ForeColor = Theme.Amber,
						BackColor = Theme.Card,
						Padding = new Padding(8, 4, 0, 0),
						AutoEllipsis = true,
						Text = ((this.lang == "fi") ? "Diagbox-telekoodaus (viite): " : "Diagbox telecoding (ref): ") + text
					};
					this.fieldTips.SetToolTip(label, (text.Length > 1200) ? (text.Substring(0, 1200) + "\u2026") : text);
					this.pnlFields.Controls.Add(label);
				}
				this.AddDoorRow();
				int hidden = 0;
				string q = (this.txtSearch != null) ? this.txtSearch.Text.Trim().ToLower() : "";
				// Speed: a big module (e.g. a BSI with mapped zones) has thousands of setting rows, and
				// building that many controls takes seconds. Past a limit, multi-setting zones start
				// collapsed and build their rows only when opened. Searching shows everything that matches.
				if (this.curMod != this.expandedFor) { this.expandedZones.Clear(); this.expandedFor = this.curMod; }
				int totalRows = 0;
				foreach (ZoneView cv in this.views) { totalRows += cv.Zone.Fields.Count; }
				bool collapseBig = q.Length == 0 && totalRows > MainForm.CollapseAboveRows;
				using (List<ZoneView>.Enumerator enumerator = this.views.GetEnumerator())
				{
					while (enumerator.MoveNext())
					{
						ZoneView v = enumerator.Current;
						v.Fs.Clear();
						v.Cs.Clear();
						v.RawBox = null;
						List<Field> list = (from f in v.Zone.Fields
						where f.Shows(v.Bytes, this.curMod.ByteOffset)
						select f).ToList<Field>();
							if (q.Length > 0)
							{
								bool zoneMatch = v.Zone.Name.ToLower().Contains(q) || v.Zone.Id.ToLower().Contains(q);
								if (!zoneMatch) { list = (from f in list where f.L(this.lang).ToLower().Contains(q) select f).ToList<Field>(); if (list.Count == 0) { continue; } }
							}
						if (v.Zone.Id == "F190")
						{
							Panel panel = this.NewRow();
							panel.Controls.Add(new Label
							{
								Left = 10,
								Top = 8,
								Width = 150,
								ForeColor = Theme.Text,
								Text = v.Zone.Id + "  VIN:"
							});
							panel.Controls.Add(new TextBox
							{
								Left = 170,
								Top = 5,
								Width = 340,
								ReadOnly = true,
								Font = Theme.Mono(10f),
								BackColor = Theme.Input,
								ForeColor = Theme.Cyan,
								BorderStyle = BorderStyle.FixedSingle,
								Text = MainForm.AsciiOf(v.Bytes)
							});
							this.pnlFields.Controls.Add(panel);
						}
						else if (list.Count >= 2)
						{
							bool open = !collapseBig || this.expandedZones.Contains(v.Zone.Id);
							Label header = new Label
							{
								AutoSize = false,
								Width = 1040,
								Height = 26,
								Margin = new Padding(2, 8, 2, 2),
								Font = MainForm.HeaderFont,
								ForeColor = Theme.Cyan,
								BackColor = Theme.Panel,
								Padding = new Padding(8, 4, 0, 0),
								AutoEllipsis = true
							};
							this.pnlFields.Controls.Add(header);
							if (open)
							{
								this.AddZoneRows(v, list, this.pnlFields.Controls.Count);
							}
							this.SetZoneHeader(header, v, list, open, collapseBig);
						}
						else if (list.Count == 1)
						{
							Field field = list[0];
							Panel panel2 = this.NewRow();
							Label label2 = new Label
							{
								Left = 10,
								Top = 8,
								Width = 430,
								ForeColor = Theme.Text,
								Text = v.Zone.Id + "  " + field.L(this.lang),
								AutoEllipsis = true
							};
							this.fieldTips.SetToolTip(label2, (string.IsNullOrEmpty(field.Desc) ? "" : (field.Desc + "\n")) + "raw: " + v.OrigHex);
							panel2.Controls.Add(label2);
							Control control = this.BuildControl(v, field, 450, 400);
							panel2.Controls.Add(control);
							this.pnlFields.Controls.Add(panel2);
							v.Fs.Add(field);
							v.Cs.Add(control);
						}
						else if (Cfg.OnlyDecoded)
						{
							hidden++;
						}
						else
						{
							Panel panel2 = this.NewRow();
							panel2.Controls.Add(new Label
							{
								Left = 10,
								Top = 8,
								Width = 430,
								ForeColor = Theme.Sub,
								Text = v.Zone.Id + "  " + v.Zone.Name + "  (raw)",
								AutoEllipsis = true
							});
							TextBox textBox = new TextBox
							{
								Left = 450,
								Top = 5,
								Width = 520,
								Font = Theme.Mono(9.5f),
								BackColor = Theme.Input,
								ForeColor = Theme.Cyan,
								BorderStyle = BorderStyle.FixedSingle,
								Text = v.PendingRaw ?? v.OrigHex
							};
							panel2.Controls.Add(textBox);
							this.pnlFields.Controls.Add(panel2);
							v.RawBox = textBox;
						}
					}
				}
				if (Cfg.OnlyDecoded && hidden > 0)
				{
					Label hideNote = new Label
					{
						AutoSize = false,
						Width = 1040,
						Height = 24,
						Margin = new Padding(2, 6, 2, 8),
						ForeColor = Theme.Sub,
						BackColor = Theme.Panel,
						Padding = new Padding(8, 4, 0, 0),
						AutoEllipsis = true,
						Text = ((this.lang == "fi") ? (hidden + " raakazonea piilotettu \u2013 poista 'Vain selke\u00e4t' n\u00e4hd\u00e4ksesi ne.") : (hidden + " raw-only zones hidden \u2013 uncheck 'Decoded only' to see them."))
					};
					this.pnlFields.Controls.Add(hideNote);
				}
				this.pnlFields.ResumeLayout();
				this.pnlFields.EndUpdate();
			}
		}

		private string IntroText(bool fi)
		{
			if (fi)
			{
				return "\u2022  Valitse yhteystapa (Arduino tai J2534) ja paina Yhdist\u00e4. Ohjelma tunnistaa auton.\n" +
					"    Tai valitse Demo ja selaa kaikkia ohjainlaitteita ja zoneja ilman autoa.\n\n" +
					"\u2022  Koko auto kysyy kaikkien ohjainlaitteiden vikakoodit ja tekee yhden raportin.\n\n" +
					"\u2022  Yksi ohjainlaite (ECU): valitse se yl\u00e4reunan pudotusvalikosta.\n\n" +
					"\u2022  Lue  \u2013  hakee ECU:n kaikki konfiguraatiozonet. Kentt\u00e4 n\u00e4kyy kytkimen\u00e4, pudotusvalikkona\n" +
					"    tai hex-kentt\u00e4n\u00e4; raaka hex n\u00e4kyy aina my\u00f6s dekoodaamattomille zoneille.\n\n" +
					"\u2022  Muuta arvot ja paina Kirjoita. Varmuuskopio tehd\u00e4\u00e4n automaattisesti ennen jokaista\n" +
					"    kirjoitusta (backup/<VIN>/<ECU>). Ei-varmistetuista ECU:ista tulee varoitus.\n\n" +
					"\u2022  Lue DTC / Tyhjenn\u00e4 DTC k\u00e4sittelee vikakoodit.  Skannaa etsii piilotetut zonet.\n\n" +
					"\u2022  Ty\u00f6kalut-valikko:  palauta konfiguraatio backupista.\n\n" +
					"\u26a0  K\u00e4yt\u00e4 omalla vastuulla, vain omaan autoosi, vakaalla j\u00e4nnitteell\u00e4.";
			}
			return "\u2022  Pick an interface (Arduino or J2534), then press Connect. The program finds out which car it is.\n" +
				"    Or pick Demo to browse every ECU and zone without a car.\n\n" +
				"\u2022  Full scan asks every unit of the car for its fault codes and writes one report.\n\n" +
				"\u2022  For one unit: select it from the drop-down at the top.\n\n" +
				"\u2022  Read  \u2013  fetches all of the ECU's config zones. A field shows as a toggle, a drop-down\n" +
				"    or a hex box; the raw hex is always shown, even for zones with no decoded fields.\n\n" +
				"\u2022  Change the values and press Write. A backup is taken automatically before every\n" +
				"    write (backup/<VIN>/<ECU>). Non-verified ECUs show a warning first.\n\n" +
				"\u2022  Read DTC / Clear DTC handle fault codes.  Scan searches for hidden zones.\n\n" +
				"\u2022  Tools menu:  live graphs, saved sessions, restore configuration from a backup.\n\n" +
				"\u26a0  Use entirely at your own risk, on a car you own, with a stable power supply.";
		}

		// Token: 0x0600008E RID: 142 RVA: 0x00009E74 File Offset: 0x00008074
		private const int CollapseAboveRows = 300;

		private static readonly Font HeaderFont = new Font(Plat.UiFont, 9f, FontStyle.Bold);

		private readonly HashSet<string> expandedZones = new HashSet<string>();

		private Module expandedFor;

		// Zone header text, and (when zones are collapsible) a click that opens or closes the zone
		// in place, without rebuilding the rest of the list.
		private void SetZoneHeader(Label header, ZoneView v, List<Field> list, bool open, bool collapsible)
		{
			string title = Cfg.OnlyDecoded ? (v.Zone.Id + "   " + v.Zone.Name) : (v.Zone.Id + "   " + v.Zone.Name + "      [" + v.OrigHex + "]");
			if (!collapsible)
			{
				header.Text = title;
				return;
			}
			header.Text = (open ? "\u25BE  " : "\u25B8  ") + title + "   (" + list.Count + ((this.lang == "fi") ? " asetusta)" : " settings)");
			header.Cursor = Cursors.Hand;
			header.Click += delegate(object s, EventArgs e)
			{
				int at = this.pnlFields.Controls.GetChildIndex(header) + 1;
				this.pnlFields.SuspendLayout();
				if (this.expandedZones.Contains(v.Zone.Id))
				{
					FieldEdits.Capture(v);
					for (int i = 0; i < v.Cs.Count; i++)
					{
						Control row = this.pnlFields.Controls[at];
						this.pnlFields.Controls.RemoveAt(at);
						row.Dispose();
					}
					v.Fs.Clear();
					v.Cs.Clear();
					this.expandedZones.Remove(v.Zone.Id);
					header.Text = "\u25B8" + header.Text.Substring(1);
				}
				else
				{
					this.AddZoneRows(v, list, at);
					this.expandedZones.Add(v.Zone.Id);
					header.Text = "\u25BE" + header.Text.Substring(1);
				}
				this.pnlFields.ResumeLayout();
			};
		}

		// One row per setting of a multi-setting zone, inserted at position 'at' in the field list.
		private void AddZoneRows(ZoneView v, List<Field> list, int at)
		{
			foreach (Field field in list)
			{
				Panel panel2 = this.NewRow();
				Label label2 = new Label
				{
					Left = 26,
					Top = 8,
					Width = 410,
					ForeColor = Theme.Text,
					Text = field.L(this.lang),
					AutoEllipsis = true
				};
				if (!string.IsNullOrEmpty(field.Desc))
				{
					this.fieldTips.SetToolTip(label2, field.Desc);
				}
				panel2.Controls.Add(label2);
				Control control = this.BuildControl(v, field, 450, 400);
				panel2.Controls.Add(control);
				this.pnlFields.Controls.Add(panel2);
				this.pnlFields.Controls.SetChildIndex(panel2, at++);
				v.Fs.Add(field);
				v.Cs.Add(control);
			}
		}

		private string BuildNewHex(ZoneView v)
		{
			return FieldEdits.BuildHex(v, this.curMod.ByteOffset, this.lang);
		}

		// Token: 0x06000096 RID: 150 RVA: 0x0000BEBC File Offset: 0x0000A0BC
		private string HintFor(Module m)
		{
			string result;
			if (m == null || Data.ZoneHints.Count == 0)
			{
				result = null;
			}
			else
			{
				string text = m.Id.ToUpper();
				string text2 = (m.Name ?? "").ToUpper();
				foreach (KeyValuePair<string, string> keyValuePair in Data.ZoneHints)
				{
					string text3 = keyValuePair.Key.ToUpper();
					if (text3.Length >= 2 && (text == text3 || text.Contains(text3) || text3.Contains(text) || text2.Contains(text3)))
					{
						return keyValuePair.Value;
					}
				}
				result = null;
			}
			return result;
		}}
}
