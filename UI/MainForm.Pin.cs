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

		// Token: 0x06000077 RID: 119 RVA: 0x00007094 File Offset: 0x00005294
		private void OpenPin()
		{
			Form form = new Form
			{
				Text = Txt.T("PIN read (immobiliser)"),
				Width = 560,
				Height = 470,
				StartPosition = FormStartPosition.CenterParent,
				Font = this.Font,
				BackColor = Theme.Bg,
				ForeColor = Theme.Text
			};
			form.Controls.Add(new Label
			{
				Left = 10,
				Top = 8,
				Width = 525,
				Height = 62,
				Text = Txt.T("The PIN is read from YOUR OWN car (e.g. to code a spare key).\n\"Sniff from car\" listens on CAN (0x072=challenge, 0x0A8=response) across an ignition cycle and cracks the 16-bit PIN (65536 options, instant). Or paste pairs manually: challenge,response in hex, one per line.")
			});
			TextBox txt = new TextBox
			{
				Left = 10,
				Top = 76,
				Width = 525,
				Height = 150,
				Multiline = true,
				Font = new Font(Plat.MonoFont, 9f),
				ScrollBars = ScrollBars.Vertical,
				Anchor = (AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right)
			};
			Button btnSniff = new Button
			{
				Left = 10,
				Top = 234,
				Width = 190,
				Text = Txt.T("Sniff from car")
			};
			Button btn = new Button
			{
				Left = 210,
				Top = 234,
				Width = 160,
				Text = Txt.T("Compute (manual)")
			};
			TextBox outp = new TextBox
			{
				Left = 10,
				Top = 272,
				Width = 525,
				Height = 150,
				Multiline = true,
				ReadOnly = true,
				Font = new Font(Plat.MonoFont, 10f),
				ScrollBars = ScrollBars.Vertical,
				Anchor = (AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right)
			};
			Func<List<long[]>, string> show = delegate(List<long[]> pairs)
			{
				string result;
				if (pairs.Count == 0)
				{
					result = Txt.T("No valid pairs.");
				}
				else
				{
					List<string> list = PinCalc.Find(pairs);
					if (list.Count == 0)
					{
						result = Txt.T("No PIN found (wrong pairs or different ECU).");
					}
					else if (list.Count == 1)
					{
						result = "PIN: " + list[0];
					}
					else
					{
						result = Txt.F("{0} candidates (add pairs): {1}", list.Count, string.Join(", ", list));
					}
				}
				return result;
			};
			btn.Click += delegate(object s, EventArgs e)
			{
				List<long[]> list = new List<long[]>();
				foreach (string text in txt.Text.Replace("\r", "").Split(new char[]
				{
					'\n'
				}))
				{
					string[] array2 = text.Trim().Split(new char[]
					{
						',',
						';',
						' ',
						'\t'
					}, StringSplitOptions.RemoveEmptyEntries);
					if (array2.Length >= 2)
					{
						try
						{
							list.Add(new long[]
							{
								Convert.ToInt64(array2[0].Replace("0x", ""), 16),
								Convert.ToInt64(array2[1].Replace("0x", ""), 16)
							});
						}
						catch
						{
						}
					}
				}
				outp.Text = show(list);
			};
			bool closed = false;
			form.FormClosed += delegate(object s, FormClosedEventArgs e) { closed = true; };
			// Run on the UI thread; the main window may already be gone when the app is closing.
			Action<Action> post = delegate(Action act)
			{
				try { this.BeginInvoke(act); } catch (InvalidOperationException) { }
			};
			btnSniff.Click += delegate(object s, EventArgs e)
			{
				ISniffer sniffer = this.trans as ISniffer;
				if (sniffer == null || this.trans == null || !this.trans.IsOpen)
				{
					MessageBox.Show(Txt.T("Sniffing needs an Arduino or ELM327 connection (VCI can't listen)."));
				}
				else
				{
					string text = Txt.T("Reading the PIN from YOUR OWN car.\n\n1) Ignition OFF.\n2) Click OK.\n3) Turn ignition ON (do not start) within ~12 s.\n\nDo a couple of cycles for uniqueness.");
					if (MessageBox.Show(text, "PIN", MessageBoxButtons.OKCancel) == DialogResult.OK)
					{
						if (this.busy)
						{
							return;
						}
						this.busy = true;
						this.SetButtons(false);
						btnSniff.Enabled = (btn.Enabled = false);
						outp.Text = Txt.T("Sniffing 0x072/0x0A8 \u2014 turn ignition on now");
						Action<List<string>> finish = delegate(List<string> list)
						{
							byte[] array = null;
							List<byte[][]> list2 = new List<byte[][]>();
							foreach (string text2 in list)
							{
								string[] array2 = text2.Split(new char[]
								{
									':'
								});
								if (array2.Length >= 3)
								{
									int num;
									byte[] array3;
									try
									{
										num = Convert.ToInt32(array2[1], 16);
										array3 = Hex.ToBytes(array2[2]);
									}
									catch
									{
										continue;
									}
									if (num == 114)
									{
										array = array3;
									}
									else if (num == 168 && array != null)
									{
										list2.Add(new byte[][]
										{
											array,
											array3
										});
									}
								}
							}
							if (list2.Count == 0)
							{
								outp.Text = Txt.T("No 0x072/0x0A8 frames.\nCheck wiring (CAN pins 6/14) or find the right IDs with the CAN listener (CanKuuntelija.ino).");
							}
							else
							{
								int[] array4 = new int[2];
								array4[0] = 1;
								int[] array5 = array4;
								foreach (int num2 in array5)
								{
									foreach (int num3 in array5)
									{
										List<long[]> list3 = new List<long[]>();
										foreach (byte[][] array8 in list2)
										{
											if (array8[0].Length >= num2 + 4 && array8[1].Length >= num3 + 4)
											{
												list3.Add(new long[]
												{
													Hex.U32(array8[0], num2),
													Hex.U32(array8[1], num3)
												});
											}
										}
										if (list3.Count != 0)
										{
											List<string> list4 = PinCalc.Find(list3);
											if (list4.Count == 1)
											{
												StringBuilder stringBuilder = new StringBuilder();
												foreach (long[] array9 in list3)
												{
													stringBuilder.AppendLine(((uint)array9[0]).ToString("X8") + "," + ((uint)array9[1]).ToString("X8"));
												}
												txt.Text = stringBuilder.ToString();
												outp.Text = Txt.F("PIN: {0}\n({1} pairs, byte offset {2}/{3})", list4[0], list3.Count, num2, num3);
												return;
											}
										}
									}
								}
								outp.Text = Txt.F("No unique PIN. Repeat the cycle or inspect raw frames:\n{0}", string.Join("\n", list.Distinct<string>().Take(24)));
							}
						};
						// Listen on a worker thread so the window keeps responding. Closing it stops the
						// listening within a second.
						new Thread(delegate()
						{
							List<string> got = new List<string>();
							string error = null;
							try
							{
								sniffer.SniffStart(114, 168);
								for (int i = 0; i < 12 && !closed; i++)
								{
									got.AddRange(sniffer.SniffCollect(1000));
									post(delegate() { if (!closed) { outp.Text += "."; } });
								}
							}
							catch (Exception ex)
							{
								error = ex.Message;
							}
							try { sniffer.SniffStop(); } catch { }
							post(delegate()
							{
								this.busy = false;
								this.SetButtons(true);
								if (closed) { return; }
								btnSniff.Enabled = (btn.Enabled = true);
								if (error != null) { outp.Text = Txt.F("Error: {0}", error); }
								else { finish(got); }
							});
						})
						{
							IsBackground = true
						}.Start();
					}
				}
			};
			form.Controls.Add(txt);
			form.Controls.Add(btnSniff);
			form.Controls.Add(btn);
			form.Controls.Add(outp);
			this.ThemeWalk(form);
			txt.Font = Theme.Mono(9.5f);
			txt.ForeColor = Theme.Cyan;
			outp.Font = Theme.Mono(10f);
			outp.ForeColor = Theme.Green;
			Theme.Btn(btnSniff, Theme.Amber, Color.Black);
			Theme.Btn(btn, Theme.Blue, Color.White);
			form.ShowDialog(this);
		}}
}
