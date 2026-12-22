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
	// Token: 0x0200000D RID: 13
	internal class ArduinoTransport : ITransport, ISniffer
	{
		// Token: 0x17000004 RID: 4
		// (get) Token: 0x06000026 RID: 38 RVA: 0x000030D8 File Offset: 0x000012D8
		// (set) Token: 0x06000027 RID: 39 RVA: 0x000030EF File Offset: 0x000012EF
		public Action<string> Log { private get; set; }

		// Token: 0x17000005 RID: 5
		// (get) Token: 0x06000028 RID: 40 RVA: 0x000030F8 File Offset: 0x000012F8
		public bool IsOpen
		{
			get
			{
				return this.sp != null && this.sp.IsOpen;
			}
		}

		// Token: 0x06000029 RID: 41 RVA: 0x00003124 File Offset: 0x00001324
		public string Open(string port)
		{
			string result;
			try
			{
				this.sp = new SerialPort(port, 115200);
				this.sp.ReadTimeout = 500;
				this.sp.WriteTimeout = 500;
				this.sp.Open();
				Thread.Sleep(2000);
				try
				{
					this.sp.ReadExisting();
				}
				catch
				{
				}
				result = "";
			}
			catch (Exception ex)
			{
				result = ex.Message;
			}
			return result;
		}

		// Token: 0x0600002A RID: 42 RVA: 0x000031C4 File Offset: 0x000013C4
		public void Close()
		{
			try
			{
				if (this.sp != null)
				{
					this.sp.Close();
				}
			}
			catch
			{
			}
		}

		// Token: 0x0600002B RID: 43 RVA: 0x00003208 File Offset: 0x00001408
		public void SelectEcu(string tx, string rx)
		{
			// The firmware answers "OK" straight away; stop waiting as soon as it does.
			this.atTx = tx;
			this.atRx = rx;
			this.Send(">" + tx + ":" + rx, new string[] { "OK" }, 300);
		}

		// Send one command and collect the answer.
		// tokens != null: stop as soon as the answer contains one of them.
		// tokens == null: stop at the first complete answer line (the firmware prints one line per
		//   answer). The old code waited the full maxMs for every such command, e.g. 300 ms for
		//   each ECU select and 250 ms for each probe even when the ECU answered in 10 ms.
		// In both cases a "response pending" line (7F xx 78) is not an answer, so the wait goes on.
		private string atTx = "", atRx = "";

		public string Send(string cmd, string[] tokens, int maxMs)
		{
			return Recorder.Pass(this.atTx, this.atRx, cmd, delegate() { return this.SendNow(cmd, tokens, maxMs); });
		}

		private string SendNow(string cmd, string[] tokens, int maxMs)
		{
			// Anything still buffered belongs to an earlier command (a late frame, a firmware
			// notice such as 7F3E03). Drop it so it can't be read as this command's answer.
			try
			{
				string stale = this.sp.ReadExisting();
				if (!string.IsNullOrEmpty(stale) && stale.Trim().Length > 0 && this.Log != null)
				{
					this.Log("(late) " + ArduinoTransport.OneLine(stale));
				}
			}
			catch
			{
			}
			this.sp.Write(cmd + "\n");
			Stopwatch stopwatch = Stopwatch.StartNew();
			StringBuilder stringBuilder = new StringBuilder();
			while (stopwatch.ElapsedMilliseconds < (long)maxMs)
			{
				string chunk = null;
				try
				{
					chunk = this.sp.ReadExisting();
				}
				catch
				{
				}
				if (!string.IsNullOrEmpty(chunk))
				{
					stringBuilder.Append(chunk);
					if (ArduinoTransport.Answered(stringBuilder.ToString(), tokens))
					{
						break;
					}
				}
				Thread.Sleep(5);
			}
			string text2 = ArduinoTransport.OneLine(stringBuilder.ToString());
			if (this.Log != null)
			{
				this.Log(cmd.PadRight(16) + " -> " + text2);
			}
			return text2.Replace(" ", "");
		}

		private static string OneLine(string raw)
		{
			string t = raw.Trim().Replace("\r", " ").Replace("\n", " ");
			while (t.Contains("  "))
			{
				t = t.Replace("  ", " ");
			}
			return t;
		}

		// True if the 7F xx 78 "busy, answer follows" reply.
		private static bool IsPending(string line)
		{
			string l = line.Replace(" ", "").Trim().ToUpperInvariant();
			return l.Length == 6 && l.StartsWith("7F") && l.EndsWith("78");
		}

		// Decide whether the text received so far is a complete answer (see Send).
		// Only complete lines count. At 115200 baud a long zone takes tens of milliseconds to
		// arrive, and the old code stopped as soon as the "62xxxx" prefix showed up, which could
		// cut the zone data short.
		internal static bool Answered(string received, string[] tokens)
		{
			string[] lines = received.Replace("\r", "").Split('\n');
			// The last element is the line still being received (empty if the text ends in \n).
			StringBuilder sb = new StringBuilder();
			for (int i = 0; i < lines.Length - 1; i++)
			{
				string l = lines[i].Replace(" ", "").Trim();
				if (l.Length == 0 || ArduinoTransport.IsPending(l))
				{
					continue;
				}
				if (tokens == null)
				{
					return true;
				}
				sb.Append(l);
			}
			if (tokens == null)
			{
				return false;
			}
			string text = sb.ToString();
			foreach (string value in tokens)
			{
				if (text.Contains(value))
				{
					return true;
				}
			}
			return false;
		}

		// Token: 0x0600002D RID: 45 RVA: 0x000033D4 File Offset: 0x000015D4
		public string SniffStart(int idA, int idB)
		{
			return this.Send("P" + idA.ToString("X3") + ":" + idB.ToString("X3"), new string[]
			{
				"SNIFFOK"
			}, 2000);
		}

		// Token: 0x0600002E RID: 46 RVA: 0x00003428 File Offset: 0x00001628
		public void SniffStop()
		{
			try
			{
				this.sp.Write("R\n");
				Thread.Sleep(150);
				this.sp.ReadExisting();
			}
			catch
			{
			}
		}

		// Token: 0x0600002F RID: 47 RVA: 0x00003478 File Offset: 0x00001678
		public List<string> SniffCollect(int ms)
		{
			List<string> list = new List<string>();
			Stopwatch stopwatch = Stopwatch.StartNew();
			StringBuilder stringBuilder = new StringBuilder();
			while (stopwatch.ElapsedMilliseconds < (long)ms)
			{
				try
				{
					stringBuilder.Append(this.sp.ReadExisting());
				}
				catch
				{
				}
				string text;
				while ((text = stringBuilder.ToString()).IndexOf('\n') >= 0)
				{
					int num = text.IndexOf('\n');
					string text2 = text.Substring(0, num).Trim();
					stringBuilder.Remove(0, num + 1);
					if (text2.StartsWith("P:"))
					{
						list.Add(text2);
						if (this.Log != null)
						{
							this.Log(text2);
						}
					}
				}
				Thread.Sleep(8);
			}
			return list;
		}

		// Token: 0x04000022 RID: 34
		private SerialPort sp;
	}
}
