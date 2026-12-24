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

		private string PromptText(string label, string def)
		{
			string res = "";
			Form f = new Form { Text = AppInfo.Name, Width = 420, Height = 170, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, BackColor = Theme.Bg, ForeColor = Theme.Text };
			Label l = new Label { Text = label, Left = 14, Top = 12, Width = 380, Height = 48, ForeColor = Theme.Text };
			TextBox t = new TextBox { Left = 14, Top = 64, Width = 380, Text = def ?? "", BackColor = Theme.Input, ForeColor = Theme.Text };
			Button ok = new Button { Text = "OK", Left = 214, Top = 95, Width = 85, Height = 28, DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = Theme.Input, ForeColor = Theme.Text };
			Button ca = new Button { Text = Txt.T("Cancel"), Left = 304, Top = 95, Width = 85, Height = 28, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, BackColor = Theme.Input, ForeColor = Theme.Text };
			f.Controls.Add(l);
			f.Controls.Add(t);
			f.Controls.Add(ok);
			f.Controls.Add(ca);
			f.AcceptButton = ok;
			f.CancelButton = ca;
			if (f.ShowDialog(this) == DialogResult.OK)
			{
				res = t.Text;
			}
			return res;
		}

		private Zone PackMapped(string zoneHex, List<int> presentIdx)
		{
			List<MappedParam> defs;
			if (!Data.MappedParams.TryGetValue(zoneHex, out defs))
			{
				return null;
			}
			MappedLayout lay = MappedLayout.Build(defs, presentIdx);
			Zone z = new Zone { Id = zoneHex, Name = Txt.F("Telecoding {0} (mapped)", zoneHex) };
			foreach (MappedLayout.Item it in lay.Items)
			{
				MappedParam mp = it.Param;
				Field f = new Field { En = mp.Label, Fi = mp.Label, Type = ((mp.Type == "bool") ? "bool" : ((mp.Type == "uint") ? "hex" : "enum")), ByteStart = it.Byte, Mask = it.Mask.ToString("X2") };
				foreach (Opt o in mp.Values)
				{
					// Copy: NormalizePsaRe changes values, and mp.Values is shared between builds.
					f.Options.Add(new Opt { En = o.En, Fi = o.Fi, Val = o.Val });
				}
				f.NormalizePsaRe();
				z.Fields.Add(f);
			}
			if (lay.UnknownIndex >= 0)
			{
				z.Name += Txt.F(" [value {0} has an unknown size, later ones left out]", lay.UnknownIndex);
			}
			return z;
		}

		private void BuildMappedZones()
		{
			if (this.curMod == null || !this.Need())
			{
				return;
			}
			if (Data.MappedParams.Count == 0)
			{
				MessageBox.Show(Txt.T("No mapped data loaded."));
				return;
			}
			// Only the 2004-era BSI has this table and these settings.
			if (this.curMod.Id != "BSI2004")
			{
				MessageBox.Show(Txt.T("This is only for the older BSI generation, from about 2004 to 2010 (KWP2000)."));
				return;
			}
			bool demo = this.trans is DemoTransport;
			this.busy = true;
			this.SetButtons(false);
			new Thread(delegate()
			{
				int added = 0;
				bool offline = false;
				try
				{
					this.trans.SelectEcu(this.curMod.Tx, this.curMod.Rx);
					this.Tx("10C0", 1200);
					Dictionary<int, List<int>> tbl = new Dictionary<int, List<int>>();
					foreach (string rootg in new string[] { "B0", "C0", "D0" })
					{
						Dictionary<int, List<int>> t = MappedLayout.ReadTable(delegate(string c) { return this.Tx(c, 1500); }, rootg);
						foreach (KeyValuePair<int, List<int>> kv in t)
						{
							tbl[(Convert.ToInt32(rootg.Substring(0, 1), 16) << 4) | kv.Key] = kv.Value;
						}
					}
					this.Tx("1081", 300);
					if (tbl.Count == 0)
					{
						// Without the car's own table the places of the values are a guess. Such a guess must
						// never end up in the settings list of a real car, where it could be written back.
						string none = Txt.T("The BSI didn't give its table (35), so the places of these settings aren't known. Nothing was added.");
						if (!demo) { this.L(none); this.BeginInvoke(new Action(delegate() { MessageBox.Show(none); })); return; }
						offline = true;
						this.L(Txt.T("Demo: no table (35) from a car, so every setting is shown and the places are a guess."));
					}
					List<Zone> newZones = new List<Zone>();
					foreach (KeyValuePair<string, List<MappedParam>> ze in Data.MappedParams)
					{
						int zoneByte = Convert.ToInt32(ze.Key, 16);
						List<int> present;
						if (offline)
						{
							present = new List<int>();
							foreach (MappedParam mp in ze.Value) { present.Add(mp.Index); }
						}
						else if (!tbl.TryGetValue(zoneByte, out present) || present.Count == 0)
						{
							continue;
						}
						Zone z = this.PackMapped(ze.Key, present);
						if (z != null && z.Fields.Count > 0) { newZones.Add(z); added += z.Fields.Count; }
					}
					this.BeginInvoke(new Action(delegate()
					{
						foreach (Zone z in newZones)
						{
							this.curMod.Zones.RemoveAll(delegate(Zone e) { return e.Id == z.Id; });
							this.curMod.Zones.Add(z);
						}
						this.PopulateModules(this.shown);
						MessageBox.Show(Txt.F("Mapped zones built: {0} zones, {1} fields.{2}", newZones.Count, added, offline ? (Txt.T("\n(Demo: the places are a guess without a car)")) : ""));
					}));
				}
				catch (Exception ex)
				{
					this.L(Txt.F("Mapped zones, {0}: {1}", this.Er, ex.Message));
				}
				finally
				{
					this.busy = false;
					try { this.BeginInvoke(new Action(delegate() { this.SetButtons(true); })); } catch (Exception) { /* form disposed/closing during shutdown */ }
				}
			}).Start();
		}

		private static List<string[]> Can2004Models()
		{
			return new List<string[]>
			{
				new string[] { "Peugeot", "1007 (full CAN, 2006-2009)", "A08" },
				new string[] { "Peugeot", "207", "A7" },
				new string[] { "Peugeot", "307", "T6" },
				new string[] { "Peugeot", "407", "D2" },
				new string[] { "Peugeot", "3008 / 5008 I", "T84" },
				new string[] { "Peugeot", "Partner II", "B9" },
				new string[] { "Peugeot", "Expert II", "G9" },
				new string[] { "Peugeot", "Bipper", "Z9" },
				new string[] { "Peugeot", "301", "A58" },
				new string[] { "Citroen", "C4 I", "B5" },
				new string[] { "Citroen", "C5 II", "X7" },
				new string[] { "Citroen", "C6", "X6" },
				new string[] { "Citroen", "Berlingo II", "B9" },
				new string[] { "Citroen", "Jumpy II", "G9" },
				new string[] { "Citroen", "Nemo", "Z9" },
				new string[] { "Citroen", "C4 Picasso I", "LA" },
				new string[] { "Citroen", "C-Elysee", "A58" }
			};
		}

		private static string VinMake(string vin)
		{
			if (string.IsNullOrEmpty(vin) || vin.Length < 3)
			{
				return "";
			}
			string w = vin.Substring(0, 3).ToUpper();
			if (w == "VF3" || w == "VR3")
			{
				return "Peugeot";
			}
			if (w == "VF7" || w == "VR7")
			{
				return "Citroen";
			}
			if (w == "VR1")
			{
				return "DS";
			}
			if (w == "W0V" || w == "W0L")
			{
				return "Opel";
			}
			return "";
		}

		// Reads the BSI part number (21 80, read-only) and matches it against the PSA-RE variant list.
		// For the 1007 it also picks the configuration unlock key, or leaves it empty when none is public.
		private void IdentifyBsi2004(Module mod, string plat)
		{
			bool is1007 = plat == "A08";
			if (is1007) { mod.Key = ""; }
			try
			{
				this.trans.SelectEcu("752", "652");
				string s = this.trans.Send("10C0", null, 1200);
				if (!s.Contains("50C0"))
				{
					this.L(Txt.F("BSI ID: no answer to 10C0 ({0}). Is the ignition on?", s));
					return;
				}
				string a80 = this.trans.Send("2180", new string[] { "6180", "7F21" }, 1500);
				string a81 = this.trans.Send("2181", new string[] { "6181", "7F21" }, 1200);
				string aFE = this.trans.Send("21FE", new string[] { "61FE", "7F21" }, 1200);
				string aB0 = this.trans.Send("21B0", new string[] { "61B0", "7F21" }, 1200);
				this.trans.Send("1081", null, 300);

				// PSA-RE 21 80: part number 1.7-5.0 (BCD), supplier 6.7-7.0, additional reference 8.7-12.0 (BCD), diag version 17
				byte[] p80 = Bsi2004Variants.Payload(a80, "80");
				string part = Bsi2004Variants.Bytes(p80, 1, 5);
				string sup = Bsi2004Variants.Bytes(p80, 6, 7);
				string addRef = Bsi2004Variants.Bytes(p80, 8, 12);
				string diagVer = Bsi2004Variants.Bytes(p80, 17, 17);
				if (part == null)
				{
					part = Bsi2004Variants.FindPart(a80);
				}
				if (part == null)
				{
					this.L(Txt.F("BSI ID: could not read the part number (21 80 -> {0}). No writes.", a80));
					return;
				}
				this.L(Txt.F("BSI part {0}, supplier {1}{2}{3}", Bsi2004Variants.FormatPart(part), Bsi2004Variants.SupplierName(sup), addRef != null ? Txt.F(", additional ref {0}", Bsi2004Variants.FormatPart(addRef)) : "", diagVer != null ? Txt.F(", diag version {0}", diagVer) : ""));
				byte[] p81 = Bsi2004Variants.Payload(a81, "81");
				string serial = Bsi2004Variants.Bytes(p81, 1, 4), date = Bsi2004Variants.Bytes(p81, 5, 7);
				if (serial != null) { this.L(Txt.F("BSI serial {0}, manufactured {1} (BCD, as stored)", serial, date)); }
				byte[] pFE = Bsi2004Variants.Payload(aFE, "FE");
				string type = Bsi2004Variants.Bytes(pFE, 10, 10), swEd = Bsi2004Variants.Bytes(pFE, 12, 13), swRef = Bsi2004Variants.Bytes(pFE, 22, 24);
				if (type != null) { this.L(Txt.F("BSI generation: {0}{1}{2}", type == "01" ? Txt.T("evolved (\"Developed\")") : (type == "FF" ? Txt.T("old generation / Transrange") : type), swEd != null ? Txt.F(", software edition {0}", swEd) : "", swRef != null ? Txt.F(", software ref {0}", swRef) : "")); }
				string vinB0 = Bsi2004Variants.Ascii(Bsi2004Variants.Payload(aB0, "B0"), 1, 17);
				if (!string.IsNullOrEmpty(vinB0)) { this.L("BSI VIN (B0): " + vinB0); }

				List<string> vars = Bsi2004Variants.VariantsOf(part);
				string lay = Bsi2004Variants.LayoutOf(vars);
				string[] k = Bsi2004Variants.Known1007Info(part);
				if (vars.Count == 0)
				{
					this.L(Txt.F("BSI ID: part {0} is not in PSA-RE, so the zone layout can't be confirmed. Treat decoded fields with care. No writes.", Bsi2004Variants.FormatPart(part)));
					return;
				}
				this.L(Txt.F("PSA-RE variants: {0}{1}; layout family: {2}", string.Join(", ", vars.ToArray()), k != null ? Txt.F(" ({0}, sold for the 1007)", k[1]) : "", lay));
				List<string> lids = Bsi2004Variants.LidsFor(vars);
				if (lids.Count > 0)
				{
					List<string> named = new List<string>();
					foreach (string l in lids) { named.Add(l + " " + Bsi2004Variants.LidName(l)); }
					this.L(Txt.F("PSA-RE documents {0} LIDs for this BSI: {1}", lids.Count, string.Join("; ", named.ToArray())));
				}
				if (lay != "main")
				{
					this.L(Txt.F("WARNING: PSA-RE gives this BSI a different layout ({0}). The decoded fields shown here use the main layout and do NOT apply; use the raw hex. Writing disabled.", lay));
					return;
				}
				if (is1007)
				{
					string key = Bsi2004Variants.SupplierKey(sup);
					if (key.Length > 0) { mod.Key = key; this.L(Txt.F("1007: configuration unlock key {0} ({1} BSI).", key, Bsi2004Variants.SupplierName(sup))); }
					else { this.L(Txt.F("1007: no public unlock key for a {0} BSI. Reading works, writing is disabled.", Bsi2004Variants.SupplierName(sup))); }
				}
			}
			catch (Exception ex)
			{
				this.L(Txt.F("BSI ID: {0}", ex.Message));
			}
		}

		private void LoadCan2004Platform(string plat)
		{
			// Prefer PSA-RE open data ("OPEN", correct byte.bit) over the Diagbox-ripped per-platform data.
			List<Zone> zones;
			if (!Data.Can2004.TryGetValue("OPEN", out zones) || zones.Count == 0)
			{
				if (!Data.Can2004.TryGetValue(plat, out zones) || zones.Count == 0)
				{
					MessageBox.Show(Txt.F("No BSI telecoding data ({0}). Awaiting PSA-RE merge / rip.", plat));
					return;
				}
			}
			string car;
			Data.Can2004Car.TryGetValue(plat, out car);
			Module mod = new Module
			{
				Id = "BSI2004",
				Name = (plat == "A08") ? "BSI 2004 Peugeot 1007 (A08, full CAN)" : ("BSI 2004 " + plat + " " + (car ?? "")),
				Tx = "752",
				Rx = "652",
				Key = "",
				Trace = "no",
				ByteOffset = 0,
				Verified = false,
				Zones = zones
			};
			List<Module> list = new List<Module> { mod };
			foreach (Module m in this.shown)
			{
				if (m.Id != "BSI2004")
				{
					list.Add(m);
				}
			}
			this.PopulateModules(list);
			this.L(Txt.F("Loaded BSI (PSA-RE open, fixed-bits): {0} {1} ({2} zones). Mapped zones hidden until packing algo. Read KWP 21<zone>, write 3B + 2783/2784.", plat, car ?? "", zones.Count));
			if (this.trans != null && this.trans.IsOpen && !(this.trans is DemoTransport) && !this.busy)
			{
				this.IdentifyBsi2004(mod, plat);
			}
			else if (plat == "A08")
			{
				this.L(Txt.T("1007: connect to the car to identify its BSI (Valeo or Siemens) from the part number."));
			}
		}

		private void ShowClassicBsi()
		{
			if (Data.Can2004.Count == 0)
			{
				Data.LoadCan2004(Plat.Res("can2004-zones.json"));
			}
			if (Data.Can2004.Count == 0)
			{
				MessageBox.Show(Txt.F("No CAN2004 data (can2004-zones.json missing).\nCopy it into {0}.", Plat.DataDir));
				return;
			}
			List<string[]> models = Can2004Models();
			Form dlg = new Form
			{
				Text = Txt.T("Classic BSI (2004) - model"),
				Width = 440,
				Height = 250,
				StartPosition = FormStartPosition.CenterParent,
				FormBorderStyle = FormBorderStyle.FixedDialog,
				MaximizeBox = false,
				MinimizeBox = false,
				BackColor = Theme.Bg,
				ForeColor = Theme.Text
			};
			Label l1 = new Label { Text = "VIN:", Left = 16, Top = 20, Width = 70, ForeColor = Theme.Text };
			TextBox tv = new TextBox { Left = 90, Top = 17, Width = 300, BackColor = Theme.Input, ForeColor = Theme.Text };
			if (!string.IsNullOrEmpty(this.vin))
			{
				tv.Text = this.vin;
			}
			Label l2 = new Label { Text = Txt.T("Make:"), Left = 16, Top = 60, Width = 70, ForeColor = Theme.Text };
			ComboBox cbMake = new ComboBox { Left = 90, Top = 57, Width = 180, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Input, ForeColor = Theme.Text };
			cbMake.Items.AddRange(new object[] { "Peugeot", "Citroen", "DS" });
			Label l3 = new Label { Text = Txt.T("Model:"), Left = 16, Top = 100, Width = 70, ForeColor = Theme.Text };
			ComboBox cbModel = new ComboBox { Left = 90, Top = 97, Width = 300, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Theme.Input, ForeColor = Theme.Text };
			EventHandler fill = delegate(object s, EventArgs e)
			{
				cbModel.Items.Clear();
				string mk = (cbMake.SelectedItem ?? "").ToString();
				foreach (string[] r in models)
				{
					if (r[0] == mk)
					{
						string tag = (Data.Can2004.ContainsKey("OPEN") || Data.Can2004.ContainsKey(r[2])) ? "" : (Txt.T(" (no data)"));
						cbModel.Items.Add(r[1] + " [" + r[2] + "]" + tag);
					}
				}
				if (cbModel.Items.Count > 0)
				{
					cbModel.SelectedIndex = 0;
				}
			};
			cbMake.SelectedIndexChanged += fill;
			Button bDec = new Button { Text = Txt.T("Decode make"), Left = 90, Top = 135, Width = 130, Height = 26, FlatStyle = FlatStyle.Flat, BackColor = Theme.Input, ForeColor = Theme.Text };
			bDec.Click += delegate(object s, EventArgs e)
			{
				string mk = VinMake(tv.Text.Trim());
				if (mk != "" && cbMake.Items.Contains(mk))
				{
					cbMake.SelectedItem = mk;
				}
				else
				{
					MessageBox.Show(Txt.T("Make not recognized from VIN WMI (chars 1-3)."));
				}
			};
			Button bOk = new Button { Text = "OK", Left = 200, Top = 175, Width = 90, Height = 28, DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = Theme.Input, ForeColor = Theme.Text };
			Button bCancel = new Button { Text = Txt.T("Cancel"), Left = 300, Top = 175, Width = 90, Height = 28, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, BackColor = Theme.Input, ForeColor = Theme.Text };
			dlg.Controls.Add(l1);
			dlg.Controls.Add(tv);
			dlg.Controls.Add(l2);
			dlg.Controls.Add(cbMake);
			dlg.Controls.Add(l3);
			dlg.Controls.Add(cbModel);
			dlg.Controls.Add(bDec);
			dlg.Controls.Add(bOk);
			dlg.Controls.Add(bCancel);
			dlg.AcceptButton = bOk;
			dlg.CancelButton = bCancel;
			string mk0 = VinMake((this.vin ?? "").Trim());
			if (mk0 != "" && cbMake.Items.Contains(mk0))
			{
				cbMake.SelectedItem = mk0;
			}
			else
			{
				cbMake.SelectedIndex = 0;
			}
			if (dlg.ShowDialog(this) == DialogResult.OK && cbModel.SelectedItem != null)
			{
				Match m = Regex.Match(cbModel.SelectedItem.ToString(), "\\[([A-Z0-9]+)\\]");
				if (m.Success)
				{
					this.LoadCan2004Platform(m.Groups[1].Value);
				}
			}
		}}
}
