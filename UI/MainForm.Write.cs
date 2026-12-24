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

		// ---- v1.11 Tools: ECU reset, full backup, secured panel, search, clone -----------

		// Generalised ECU reset for the currently selected ECU (soft/key-off/hard fallbacks).
		private void DoEcuReset()
		{
			if (this.BlockedReadOnly()) { return; }
			if (!this.Need()) { return; }
			if (this.OnlyReads()) { return; }
			bool fi = this.lang == "fi";
			if (this.curMod == null) { MessageBox.Show(fi ? "Valitse ECU." : "Select an ECU."); return; }
			if (MessageBox.Show((fi ? "Buutataanko " : "Reboot ") + this.curMod.Id + "?", "ECU reset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { return; }
			try
			{
				this.trans.SelectEcu(this.curMod.Tx, this.curMod.Rx);
				this.Tx(Module.IsKwp2004(this.curMod.Id) ? "10C0" : "1003", 1500);
				string[] subs = new string[] { "1103", "1101", "1102" };
				bool done = false;
				foreach (string s in subs)
				{
					string r = this.Tx(s, 3000);
					if (r != null && r.Contains("51" + s.Substring(2))) { this.L(this.curMod.Id + " ECUReset " + s + " -> " + r); done = true; break; }
					this.L("ECUReset " + s + " -> " + r);
				}
				this.Tx(Module.IsKwp2004(this.curMod.Id) ? "1081" : "1001", 300);
				MessageBox.Show(done ? (fi ? "ECU buuttaa." : "ECU rebooting.") : (fi ? "ECUReset ei onnistunut (ks. loki)." : "ECUReset failed (see log)."));
			}
			catch (Exception ex) { this.L(this.Er + " reset: " + ex.Message); }
		}

		// Token: 0x06000092 RID: 146 RVA: 0x0000A2D0 File Offset: 0x000084D0
		private void DoWrite()
		{
			if (this.BlockedReadOnly()) { return; }
			if (this.NoUnlockKey()) { return; }
			if (this.Need())
			{
				if (this.views.Count == 0)
				{
					MessageBox.Show((this.lang == "fi") ? "Lue ensin." : "Read first.");
				}
				else
				{
					List<KeyValuePair<ZoneView, string>> list = new List<KeyValuePair<ZoneView, string>>();
					try
					{
						foreach (ZoneView zoneView in this.views)
						{
							string text = this.BuildNewHex(zoneView);
							if (!text.Equals(zoneView.OrigHex, StringComparison.OrdinalIgnoreCase))
							{
								list.Add(new KeyValuePair<ZoneView, string>(zoneView, text));
							}
						}
					}
					catch (Exception ex)
					{
						MessageBox.Show(((this.lang == "fi") ? "Virheellinen sy\u00f6te: " : "Invalid input: ") + ex.Message);
						return;
					}
					if (list.Count == 0)
					{
						MessageBox.Show((this.lang == "fi") ? "Ei muutoksia." : "No changes.");
					}
					else
					{
						// VIN lock: refuse the write if the read config carries an F190 VIN that differs
						// from the connected car (guards against writing a config read from another car).
						try
						{
							ZoneView f190v = this.views.FirstOrDefault((ZoneView zv) => zv.Zone != null && zv.Zone.Id == "F190");
							if (f190v != null && this.IsValidVin(this.vin))
							{
								string cfgVin = MainForm.AsciiOf(f190v.Bytes);
								if (this.IsValidVin(cfgVin) && !string.Equals(cfgVin, this.vin, StringComparison.OrdinalIgnoreCase))
								{
									MessageBox.Show((this.lang == "fi") ? ("VIN-lukko: luetun konfiguraation VIN (" + cfgVin + ") ei t\u00e4sm\u00e4\u00e4 auton VINiin (" + this.vin + ").\n\nKirjoitus estetty. Lue konfiguraatio uudelleen t\u00e4st\u00e4 autosta.") : ("VIN lock: the read config's VIN (" + cfgVin + ") does not match the connected car (" + this.vin + ").\n\nWrite blocked. Re-read the configuration from this car."), (this.lang == "fi") ? "VIN-lukko" : "VIN lock", MessageBoxButtons.OK, MessageBoxIcon.Stop);
									return;
								}
							}
						}
						catch (Exception vinEx)
						{
							// Fail closed: if the check itself breaks, don't write.
							this.L("VIN lock check failed: " + vinEx.Message);
							MessageBox.Show((this.lang == "fi") ? "VIN-tarkistus ep\u00e4onnistui, joten kirjoitus estettiin." : "The VIN check failed, so the write was blocked.", "VIN lock", MessageBoxButtons.OK, MessageBoxIcon.Stop);
							return;
						}
						StringBuilder stringBuilder = new StringBuilder();
						if (!this.curMod.Verified)
						{
							stringBuilder.AppendLine((this.lang == "fi") ? "! T\u00e4m\u00e4n ECU:n avainta EI ole varmistettu autolla - kirjoitus voi ep\u00e4onnistua (avaus hyl\u00e4t\u00e4\u00e4n). Lukeminen on turvallista.\n" : "! This ECU's key is NOT car-verified - write may fail (unlock rejected). Reading is safe.\n");
						}
						bool anySecured = false;
						foreach (KeyValuePair<ZoneView, string> keyValuePair in list)
						{
							string zid0 = keyValuePair.Key.Zone.Id;
							bool sec = this.securedMod == this.curMod && this.securedIds != null && this.securedIds.Contains(zid0.ToUpper());
							if (sec) { anySecured = true; }
							stringBuilder.AppendLine(string.Concat(new string[]
							{
								sec ? "[SEC] " : "",
								zid0,
								":  ",
								keyValuePair.Key.OrigHex,
								"  ->  ",
								keyValuePair.Value
							}));
							try
							{
								byte[] nb = Hex.ToBytes(keyValuePair.Value);
								foreach (string d in this.DecodeZoneDiff(keyValuePair.Key, nb)) { stringBuilder.AppendLine("        " + d); }
							}
							catch { }
						}
						if (anySecured)
						{
							stringBuilder.AppendLine();
							stringBuilder.AppendLine((this.lang == "fi") ? "[SEC] = suojattu zone (2104-listalla). Virheellinen arvo voi lukita toiminnon." : "[SEC] = secured zone (in the 2104 list). A wrong value may lock the function.");
						}
						if (MessageBox.Show(((this.lang == "fi") ? "Kirjoitetaanko n\u00e4m\u00e4 zonet?\n\n" : "Write these zones?\n\n") + stringBuilder, (this.lang == "fi") ? "Vahvista" : "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation) == DialogResult.Yes)
						{
							if (anySecured && MessageBox.Show((this.lang == "fi") ? "T\u00e4m\u00e4 kirjoitus koskee SUOJATTUJA zoneja (2104). Jatketaanko?" : "This write touches SECURED zones (2104). Continue?", (this.lang == "fi") ? "Suojatut zonet" : "Secured zones", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { return; }
							try
							{
								string str = this.SaveBackup();
								this.L(((this.lang == "fi") ? "Varmuuskopio: " : "Backup: ") + str);
							}
							catch (Exception ex)
							{
								MessageBox.Show(((this.lang == "fi") ? "Varmuuskopio ep\u00e4onnistui: " : "Backup failed: ") + ex.Message + ((this.lang == "fi") ? "\n\nKirjoitusta EI tehty." : "\n\nWrite aborted."));
								return;
							}
							try
							{
								if (this.OpenSession())
								{
									bool kwpSec = (this.curMod != null && this.curMod.Zones != null && this.curMod.Zones.Count > 0 && this.curMod.Zones[0].Id.Length == 2); string text2 = this.Tx(kwpSec ? "2783" : "2703", 800);
									int num = text2.IndexOf(kwpSec ? "6783" : "6703");
									if (num < 0)
									{
										this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
										this.L(this.Er + ": no seed.");
									}
									else
									{
										byte[] chg = Hex.ToBytes(text2.Substring(num + 4, 8));
										string str2 = Sk.Key(this.curMod.Key, chg);
										if (!this.Tx((kwpSec ? "2784" : "2704") + str2, 800).Contains(kwpSec ? "6784" : "6704"))
										{
											this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
											this.L(this.Er + ": unlock rejected (wrong key?).");
										}
										else
										{
											List<KeyValuePair<string, string>> preWrite = new List<KeyValuePair<string, string>>();
											foreach (KeyValuePair<ZoneView, string> kv0 in list) { preWrite.Add(new KeyValuePair<string, string>(kv0.Key.Zone.Id, kv0.Key.OrigHex)); }
											int preDtc = this.DtcCountInSession();
											List<string> changedIds = new List<string>();
											// Every zone the ECU accepted a write for, verified or not. Rollback uses this:
											// a zone whose read-back did not match is the one most likely to need undoing.
											List<string> acceptedIds = new List<string>();
											int num2 = 0;
											foreach (KeyValuePair<ZoneView, string> keyValuePair in list)
											{
												ZoneView zoneView = keyValuePair.Key;
												string text = keyValuePair.Value;
												string id = zoneView.Zone.Id;
												string text3 = this.ReadZone(id, 800);
												if (text3 == null || !text3.Equals(zoneView.OrigHex, StringComparison.OrdinalIgnoreCase))
												{
													this.L(string.Concat(new string[]
													{
														"GUARD ",
														id,
														": ",
														text3,
														" != ",
														zoneView.OrigHex,
														((this.lang == "fi") ? " - ohitettu." : " - skipped.")
													}));
													this.AppendChangeLog(this.curMod, id, zoneView.OrigHex, text, "GUARD-SKIP:" + text3);
												}
												else if (!this.Tx((((id).Length == 2) ? "3B" : "2E") + id + text, 2000).Contains((((id).Length == 2) ? "7B" : "6E") + id))
												{
													this.L(this.Er + " " + id + ((this.lang == "fi") ? ": kirjoitus hyl\u00e4tty." : ": write rejected."));
													this.AppendChangeLog(this.curMod, id, zoneView.OrigHex, text, "REJECTED");
												}
												else
												{
													acceptedIds.Add(id);
													string text4 = this.ReadZone(id, 800);
													bool flag = text4 != null && text4.Equals(text, StringComparison.OrdinalIgnoreCase);
													if (this.curMod.Trace == "yes" || this.curMod.Trace == "try")
													{
														string text5 = this.Tx("2E2901FD000000010101", 2000);
														if (text5.Contains("6E2901"))
														{
															this.L("2901 " + id + " OK.");
														}
														else if (this.curMod.Trace == "yes")
														{
															this.L(string.Concat(new string[]
															{
																"WARN 2901 ",
																id,
																" (",
																text5,
																")."
															}));
														}
													}
													if (flag)
													{
														this.AppendChangeLog(this.curMod, id, zoneView.OrigHex, text, "OK");
														changedIds.Add(id);
														FieldEdits.Accept(zoneView, text);
														num2++;
														this.L("OK " + id + " -> " + text);
													}
													else
													{
														this.L(this.Check + id + ": " + text4);
														this.AppendChangeLog(this.curMod, id, zoneView.OrigHex, text, "VERIFY-FAIL:" + text4);
													}
												}
											}
											// Auto-verify: if any zone failed to verify or new DTCs appeared, offer to roll back.
											int postDtc = this.DtcCountInSession();
											bool verifyFail = num2 < list.Count;
											bool dtcRose = preDtc >= 0 && postDtc > preDtc;
											if (acceptedIds.Count > 0 && (verifyFail || dtcRose))
											{
												string rbMsg = (this.lang == "fi") ? "Kirjoituksen j\u00e4lkeen havaittiin ongelma:\n" : "A problem was detected after the write:\n";
												if (verifyFail) { rbMsg += (this.lang == "fi") ? ("- osa zoneista ei verifioitunut (" + num2 + "/" + list.Count + ").\n") : ("- some zones did not verify (" + num2 + "/" + list.Count + ").\n"); }
												if (dtcRose) { rbMsg += (this.lang == "fi") ? ("- uusia vikakoodeja (DTC " + preDtc + " -> " + postDtc + ").\n") : ("- new DTCs appeared (DTC " + preDtc + " -> " + postDtc + ").\n"); }
												rbMsg += (this.lang == "fi") ? "\nPalautetaanko kirjoitetut zonet alkuper\u00e4isiin arvoihin?" : "\nRoll the written zones back to their original values?";
												if (MessageBox.Show(rbMsg, (this.lang == "fi") ? "Automaattinen palautus" : "Auto rollback", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
												{
													int rbOk = 0;
													foreach (KeyValuePair<string, string> pw in preWrite)
													{
														if (!acceptedIds.Contains(pw.Key)) { continue; }
														string back = this.Tx((((pw.Key).Length == 2) ? "3B" : "2E") + pw.Key + pw.Value, 2000);
														if (back != null && back.Contains((((pw.Key).Length == 2) ? "7B" : "6E") + pw.Key)) { rbOk++; ZoneView rv = this.views.FirstOrDefault((ZoneView z) => z.Zone.Id == pw.Key); if (rv != null) { FieldEdits.Accept(rv, pw.Value); } this.AppendChangeLog(this.curMod, pw.Key, "(rollback)", pw.Value, "ROLLBACK-OK"); this.L("ROLLBACK " + pw.Key + " -> " + pw.Value); }
														else { this.AppendChangeLog(this.curMod, pw.Key, "(rollback)", pw.Value, "ROLLBACK-FAIL"); this.L("ROLLBACK FAIL " + pw.Key + ": " + back); }
													}
													MessageBox.Show(((this.lang == "fi") ? "Palautettu " : "Rolled back ") + rbOk + "/" + acceptedIds.Count + ((this.lang == "fi") ? " zonea. Lue konfiguraatio uudelleen." : " zones. Re-read the configuration."));
												}
											}
											this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
											this.Render();
											MessageBox.Show(string.Concat(new object[]
											{
												(this.lang == "fi") ? "Kirjoitettu " : "Written ",
												num2,
												"/",
												list.Count,
												(this.lang == "fi") ? " zonea." : " zones."
											}));
											if (num2 > 0 && this.IsInfotainment(this.curMod))
											{
												if (MessageBox.Show((this.lang == "fi") ? "Kirjoitus valmis. Buutataanko RCC/NAC nyt, jotta muutokset tulevat voimaan?" : "Write done. Reboot the RCC/NAC now so the changes take effect?", (this.lang == "fi") ? "Buuttaa RCC/NAC" : "Reboot RCC/NAC", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
												{
													try
													{
														this.Tx("1003", 1500);
														string rb = this.Tx("1103", 3000);
														if (rb != null && rb.Contains("5103")) { this.L((this.lang == "fi") ? "RCC/NAC buuttaa (5103)." : "RCC/NAC rebooting (5103)."); }
														else { this.L("ECUReset 1103 -> " + rb); }
													}
													catch (Exception rex) { this.L(this.Er + " reboot: " + rex.Message); }
												}
											}
										}
									}
								}
							}
							catch (Exception ex)
							{
								try
								{
									this.Tx((this.curMod != null && (Module.IsKwp2004(this.curMod.Id))) ? "1081" : "1001", 300);
								}
								catch
								{
								}
								this.L(this.Er + " write: " + ex.Message);
								this.Render();
							}
						}
					}
				}
			}
		}

		private List<ProfMod> Profile(string name)
		{
			List<ProfMod> l = new List<ProfMod>();
			if (name == "ACC")
			{
				l.Add(new ProfMod { Name = "BSI", Tx = "752", Rx = "652", Key = "B4E0", Trace = "yes", Ops = { new ProfOp { Zone = "2348", At = 0, Val = "05" } } });
				l.Add(new ProfMod { Name = "ARTIV radar", Tx = "6B6", Rx = "696", Key = "EFCA", Trace = "try", Ops = { new ProfOp { Zone = "2101", At = 1, Val = "F7" } } });
				l.Add(new ProfMod { Name = "CVM camera", Tx = "74A", Rx = "64A", Key = "E2E5", Trace = "try", Ops = { new ProfOp { Zone = "2101", At = 2, Val = "8D" } } });
				l.Add(new ProfMod { Name = "VCU", Tx = "6A2", Rx = "682", Key = "0107", Trace = "try", Ops = { new ProfOp { Zone = "2101", At = 3, Val = "6F" } } });
				l.Add(new ProfMod { Name = "ESP", Tx = "6AD", Rx = "68D", Key = "BC93", Trace = "try", Ops = { new ProfOp { Zone = "2101", At = 33, Val = "EF" } } });
			}
			else if (name == "PARK")
			{
				l.Add(new ProfMod { Name = "BSI", Tx = "752", Rx = "652", Key = "B4E0", Trace = "yes", Ops = { new ProfOp { Zone = "2300", At = 0, Val = "37" }, new ProfOp { Zone = "2470", At = 0, Val = "01" } } });
				l.Add(new ProfMod { Name = "AAS park assist", Tx = "75D", Rx = "65D", Key = "B6F0", Trace = "try", Ops = { new ProfOp { Zone = "2101", At = 0, Val = "13" } } });
				l.Add(new ProfMod { Name = "ESP", Tx = "6AD", Rx = "68D", Key = "BC93", Trace = "try", Ops = { new ProfOp { Zone = "2101", At = 34, Val = "9F" } } });
				l.Add(new ProfMod { Name = "DAE steering", Tx = "6B5", Rx = "695", Key = "2105", Trace = "try", Ops = { new ProfOp { Zone = "2101", At = 1, Val = "CE" } } });
				l.Add(new ProfMod { Name = "RCC infotainment", Tx = "764", Rx = "664", Key = "F107", Trace = "try", Ops = { new ProfOp { Zone = "210C", Set = "A010" }, new ProfOp { Zone = "2133", Set = "0E0100000E04" } } });
			}
			return l;
		}

		private string ReadZoneRaw(ITransport tr, string zone)
		{
			return ProtocolCore.ReadZoneRaw(tr, zone);
		}

		private void ApplyProfile(string name, string label)
		{
			if (this.BlockedReadOnly()) { return; }
			if (this.busy) { return; }
			if (this.trans == null || !this.trans.IsOpen) { MessageBox.Show((this.lang == "fi") ? "Ei yhteytt\u00e4." : "Not connected."); return; }
			bool fi = this.lang == "fi";
			// The ready profiles hold e-2008 values for newer (UDS) modules.
			if (this.kwpBsi)
			{
				MessageBox.Show(fi ? "Valmiit profiilit ovat vain e-2008:lle. T\u00e4ss\u00e4 autossa on 2004-sukupolven BSI." : "The ready profiles are for the e-2008 only. This car has a 2004-generation BSI, so nothing was sent.", "Profile", MessageBoxButtons.OK, MessageBoxIcon.Stop);
				return;
			}
			List<ProfMod> prof = this.Profile(name);
			StringBuilder sb = new StringBuilder();
			sb.AppendLine((fi ? "Profiili: " : "Profile: ") + label);
			sb.AppendLine(fi ? "Kirjoitetaan N\u00c4IHIN moduuleihin kerralla:" : "Writes to ALL these modules at once:");
			sb.AppendLine("");
			foreach (ProfMod m in prof)
			{
				sb.AppendLine(m.Name + "  (" + m.Tx + ":" + m.Rx + ")");
				foreach (ProfOp op in m.Ops)
				{
					sb.AppendLine("    " + op.Zone + ((op.Set != null) ? (" = " + op.Set) : ("  byte" + op.At + " = " + op.Val)));
				}
			}
			sb.AppendLine("");
			sb.AppendLine(fi ? "Varmuuskopio otetaan ennen jokaista kirjoitusta. Varmista ett\u00e4 kyseess\u00e4 on OIKEA auto (e-2008). Jatketaanko?" : "A backup is taken before each write. Make sure this is the RIGHT car (e-2008). Continue?");
			if (MessageBox.Show(sb.ToString(), (fi ? "Kirjoita profiili" : "Write profile"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { return; }
			this.busy = true;
			this.SetButtons(false);
			ITransport tr = this.trans;
			new Thread(delegate()
			{
				int okMods = 0; int okWrites = 0; int total = 0;
				foreach (ProfMod m in prof)
				{
					try
					{
						tr.SelectEcu(m.Tx, m.Rx);
						try
						{
							List<KeyValuePair<string, string>> brows = new List<KeyValuePair<string, string>>();
							foreach (ProfOp op in m.Ops) { string cur0 = this.ReadZoneRaw(tr, op.Zone); if (cur0 != null) { brows.Add(new KeyValuePair<string, string>(op.Zone, cur0)); } }
							if (brows.Count > 0) { Module bm = new Module { Id = m.Name.Replace(" ", "_"), Name = m.Name, Tx = m.Tx, Rx = m.Rx, Key = m.Key, Trace = m.Trace, ByteOffset = 0 }; string bp = this.SaveBackupRows(bm, brows); this.L(((fi) ? "Varmuuskopio: " : "Backup: ") + bp); }
						}
						catch (Exception be) { this.L("WARN backup " + m.Name + ": " + be.Message); }
						if (!tr.Send("1003", null, 1200).Contains("5003")) { this.L(this.Er + " 1003 (" + m.Name + (fi ? ") - ohitettu." : ") - skipped.")); continue; }
						string sr = tr.Send("2703", null, 900); int si = sr.IndexOf("6703");
						if (si < 0) { tr.Send("1001", null, 300); this.L(this.Er + ": no seed (" + m.Name + ")."); continue; }
						string keyAns = Sk.Key(m.Key, Hex.ToBytes(sr.Substring(si + 4, 8)));
						if (!tr.Send("2704" + keyAns, null, 900).Contains("6704")) { tr.Send("1001", null, 300); this.L(this.Er + ": unlock rejected (" + m.Name + (fi ? ") - ohitettu." : ") - skipped.")); continue; }
						foreach (ProfOp op in m.Ops)
						{
							total++;
							string cur = this.ReadZoneRaw(tr, op.Zone);
							if (cur == null) { this.L(this.Er + " " + m.Name + " " + op.Zone + (fi ? ": luku ep\u00e4onnistui." : ": read failed.")); continue; }
							string newHex;
							if (op.Set != null) { newHex = op.Set.ToUpper(); }
							else { byte[] b = Hex.ToBytes(cur); if (op.At < b.Length) { b[op.At] = Convert.ToByte(op.Val, 16); } else { this.L(this.Er + " " + m.Name + " " + op.Zone + ": byte" + op.At + (fi ? " ei mahdu." : " is past the end.")); continue; } newHex = Hex.ToStr(b, b.Length); }
							if (newHex.Equals(cur, StringComparison.OrdinalIgnoreCase)) { this.L("OK " + m.Name + " " + op.Zone + (fi ? ": jo asetettu." : ": already set.")); okWrites++; continue; }
							string w = tr.Send("2E" + op.Zone + newHex, null, 2000);
							if (!w.Contains("6E" + op.Zone)) { this.L(this.Er + " " + m.Name + " " + op.Zone + (fi ? ": kirjoitus hyl\u00e4tty (" : ": write rejected (") + w + ")."); continue; }
							string re = this.ReadZoneRaw(tr, op.Zone);
							if (re != null && re.StartsWith(newHex, StringComparison.OrdinalIgnoreCase)) { okWrites++; this.L("OK " + m.Name + " " + op.Zone + " -> " + newHex); } else { this.L(this.Check + m.Name + " " + op.Zone + ": " + re); }
							if (m.Trace == "yes" || m.Trace == "try") { string ts = tr.Send("2E2901FD000000010101", null, 2000); if (ts.Contains("6E2901")) { this.L("2901 " + m.Name + " OK."); } else if (m.Trace == "yes") { this.L("WARN 2901 " + m.Name + " (" + ts + ")."); } }
						}
						tr.Send("1001", null, 300);
						okMods++;
					}
					catch (Exception ex)
					{
						try { tr.Send("1001", null, 300); } catch { /* best-effort session close on the error path; transport may already be down */ }
						this.L(this.Er + " " + m.Name + ": " + ex.Message);
					}
				}
				int fm = okMods; int fw = okWrites; int ft = total;
				this.BeginInvoke(new Action(delegate()
				{
					this.busy = false;
					this.SetButtons(true);
					MessageBox.Show((fi ? ("Profiili kirjoitettu.\nModuuleja: " + fm + "/" + prof.Count + "\nZoneja: " + fw + "/" + ft + "\n\nTee virtasykli (sytytys pois ~30 s) ja aja Tyhjenn\u00e4 DTC jokaiselle moduulille.") : ("Profile written.\nModules: " + fm + "/" + prof.Count + "\nZones: " + fw + "/" + ft + "\n\nDo a power cycle and clear DTCs on each module.")), (fi ? "Valmis" : "Done"));
				}));
			})
			{ IsBackground = true }.Start();
		}}
}
