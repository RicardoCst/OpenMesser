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
	// Token: 0x02000008 RID: 8
	internal static class Sk
	{
		// Token: 0x06000016 RID: 22 RVA: 0x00002D6C File Offset: 0x00000F6C
		private static int Transform(int msb, int lsb, int[] sec)
		{
			int num = (msb & 255) << 8 | (lsb & 255);
			if (num > 32767)
			{
				num -= 65536;
			}
			int num2 = (int)Math.Truncate((double)num / (double)sec[0]);
			int num3 = num - num2 * sec[0];
			int num4 = num3 * sec[2] - num2 * sec[1];
			if (num4 < 0)
			{
				num4 += sec[0] * sec[2] + sec[1];
			}
			return num4;
		}

		// Token: 0x06000017 RID: 23 RVA: 0x00002DEC File Offset: 0x00000FEC
		public static string Key(string key2, byte[] chg)
		{
			int msb = Convert.ToInt32(key2.Substring(0, 2), 16);
			int lsb = Convert.ToInt32(key2.Substring(2, 2), 16);
			int num = Sk.Transform(msb, lsb, Data.Sec1) | Sk.Transform((int)chg[0], (int)chg[3], Data.Sec2);
			int num2 = Sk.Transform((int)chg[1], (int)chg[2], Data.Sec1) | Sk.Transform(num >> 8, num & 255, Data.Sec2);
			return (((long)num << 16 | (long)((ulong)num2)) & 0xFFFFFFFFL).ToString("X8");
		}
	}
	// UI-independent protocol primitives, reusable by any front-end (Windows/Android).
	// Byte sequences are identical to the original MainForm implementation; a 2-hex
	// zone is KWP2000-on-CAN (21/61), a 4-hex zone is UDS (22/62). See Records for the other forms.
	internal static class ProtocolCore
	{
		// "Busy, ask again" (7F xx 21). A unit that has just woken up answers this for a moment.
		public static bool Busy(string answer, string request)
		{
			string a = answer ?? "";
			return request.Length >= 2 && a.EndsWith("7F" + request.Substring(0, 2) + "21", StringComparison.OrdinalIgnoreCase) && a.Length % 2 == 0;
		}

		public const int BusyTries = 5;

		// Sends a question, and sends it again while the unit says it is busy.
		public static string Ask(ITransport tr, string cmd, string[] tokens, int ms, int tries, int waitMs)
		{
			string a = tr.Send(cmd, tokens, ms) ?? "";
			for (int i = 1; i < tries && Busy(a, cmd); i++)
			{
				Thread.Sleep(waitMs);
				a = tr.Send(cmd, tokens, ms) ?? "";
			}
			return a;
		}

		public static string Ask(ITransport tr, string cmd, string[] tokens, int ms) { return Ask(tr, cmd, tokens, ms, BusyTries, 200); }

		// Read one zone; returns the data hex (without the service/zone echo) or null if the ECU did not answer OK.
		public static string ReadZone(ITransport tr, string zone, int ms)
		{
			string req = Records.Request(zone), okPrefix = Records.Ok(zone), errPrefix = "7F" + req.Substring(0, 2);
			string resp = Ask(tr, req, new string[] { okPrefix, errPrefix }, ms);
			int at = Hex.Find(resp, okPrefix);
			return (at < 0) ? null : resp.Substring(at + okPrefix.Length);
		}

		// Same as ReadZone with a fixed 900 ms timeout; kept as a separate name for existing call sites.
		public static string ReadZoneRaw(ITransport tr, string zone)
		{
			bool kwp = (zone.Length == 2);
			string resp = tr.Send((kwp ? "21" : "22") + zone, new string[] { (kwp ? "61" : "62") + zone, kwp ? "7F21" : "7F22" }, 900);
			int at = Hex.Find(resp, (kwp ? "61" : "62") + zone);
			if (at < 0) { return null; }
			return resp.Substring(at + 2 + zone.Length);
		}
	}
	// Token: 0x02000009 RID: 9
	// Finds out which modules answer. Newer (UDS) and 2004-era (KWP2000) modules open a session with
	// different commands and can share one address (every BSI is 752/652), so each address is asked
	// once per protocol. A session that opens is closed again right away.
	internal class EcuProbe
	{
		private enum Reply { None, Refused, Opened }

		private readonly ITransport tr;

		private readonly Dictionary<string, Reply> seen = new Dictionary<string, Reply>();

		public EcuProbe(ITransport tr) { this.tr = tr; }

		// Part number record of the one-file pack's modules that share their address with others (engines, brakes).
		private readonly Dictionary<string, byte[]> parts = new Dictionary<string, byte[]>();

		private static string CarKey(Module m) { return m.Tx + ":" + m.Rx + ":car" + (Module.IsKwp2004(m.Id) ? "" : ":uds"); }

		// The units of the car's pack: any of their ways to open a session counts.
		private void AskCar(Module m)
		{
			if (this.seen.ContainsKey(CarKey(m))) { return; }
			Reply r = Reply.None;
			try
			{
				string answer;
				string close = EcuSession.Open(this.tr, m, 350, out answer);
				if (close != null)
				{
					r = (close.Length > 0) ? Reply.Opened : Reply.Refused;
					string note;
					if (m.Asked.Home == null) { MainList.Take(m, EcuSession.Who(this.tr, m), out note); }
					else if (m.Asked.Home.At(m.Tx).Count > 1) { this.parts[CarKey(m)] = EcuSession.PartRecord(this.tr, m); }
					EcuSession.Close(this.tr, close);
				}
			}
			catch
			{
			}
			this.seen[CarKey(m)] = r;
		}

		private static string KeyOf(Module m, bool kwp) { return m.Tx + ":" + m.Rx + (kwp ? ":kwp" : ":uds"); }

		public void Ask(Module m)
		{
			if (m.Car != null) { this.AskCar(m); return; }
			string key = KeyOf(m, Module.IsKwp2004(m.Id));
			if (this.seen.ContainsKey(key)) { return; }
			Reply r = Reply.None;
			try
			{
				this.tr.SelectEcu(m.Tx, m.Rx);
				string text = this.tr.Send(Module.OpenCmd(m.Id), null, 350);
				if (Hex.Find(text, Module.OpenOk(m.Id)) >= 0)
				{
					r = Reply.Opened;
					this.tr.Send(Module.CloseCmd(m.Id), null, 200);
				}
				else if (Hex.Find(text, "7F10") >= 0)
				{
					r = Reply.Refused;
				}
			}
			catch
			{
			}
			this.seen[key] = r;
		}

		// Call after every module was asked. A module that refused the session is still there, unless
		// the same address opened a session in the other protocol: then it is that other module.
		public bool Present(Module m)
		{
			bool kwp = Module.IsKwp2004(m.Id);
			Reply own, other, car;
			this.seen.TryGetValue(CarKey(m), out car);
			if (m.Car != null)
			{
				this.seen.TryGetValue(KeyOf(m, !kwp), out other);
				if (kwp && other != Reply.Opened) { this.seen.TryGetValue(CarKey(m) + ":uds", out other); }
				if (!kwp && other != Reply.Opened) { this.seen.TryGetValue(CarKey(m).Replace(":uds", ""), out other); }
				if (car == Reply.None || (car == Reply.Refused && other == Reply.Opened)) { return false; }
				if (m.Asked.Home == null) { return true; }
				byte[] part;
				CarModule real = this.parts.TryGetValue(CarKey(m), out part) ? m.Asked.Home.Identify(m.Tx, part) : null;
				// Part number unknown: every module that can sit here stays in the list.
				return real == null || real == m.Car;
			}
			this.seen.TryGetValue(KeyOf(m, kwp), out own);
			this.seen.TryGetValue(KeyOf(m, !kwp), out other);
			if (own != Reply.Refused) { return own == Reply.Opened; }
			// A unit from the car's pack that opened in the other protocol counts too: "7F1012" from a 2004-era
			// brake unit doesn't make it a newer one.
			Reply car2;
			this.seen.TryGetValue(m.Tx + ":" + m.Rx + ":car" + (kwp ? ":uds" : ""), out car2);
			return other != Reply.Opened && car != Reply.Opened && car2 != Reply.Opened;
		}
	}
	internal static class PinCalc
	{
		// Token: 0x06000018 RID: 24 RVA: 0x00002E80 File Offset: 0x00001080
		private static byte[] B4(long v)
		{
			return new byte[]
			{
				(byte)(v >> 24 & 255L),
				(byte)(v >> 16 & 255L),
				(byte)(v >> 8 & 255L),
				(byte)(v & 255L)
			};
		}

		// Token: 0x06000019 RID: 25 RVA: 0x00002ED4 File Offset: 0x000010D4
		public static List<string> Find(List<long[]> pairs)
		{
			List<string> list = new List<string>();
			List<string> result;
			if (pairs.Count == 0)
			{
				result = list;
			}
			else
			{
				byte[] chg = PinCalc.B4(pairs[0][0]);
				string b = ((uint)pairs[0][1]).ToString("X8");
				for (int i = 0; i <= 65535; i++)
				{
					string text = i.ToString("X4");
					if (!(Sk.Key(text, chg) != b))
					{
						bool flag = true;
						for (int j = 1; j < pairs.Count; j++)
						{
							if (Sk.Key(text, PinCalc.B4(pairs[j][0])) != ((uint)pairs[j][1]).ToString("X8"))
							{
								flag = false;
								break;
							}
						}
						if (flag)
						{
							list.Add(text);
						}
					}
				}
				result = list;
			}
			return result;
		}
	}
	// Token: 0x0200000A RID: 10
	internal static class Hex
	{
		// Token: 0x0600001A RID: 26 RVA: 0x00002FF0 File Offset: 0x000011F0
		public static byte[] ToBytes(string h)
		{
			h = (h ?? "").Trim().Replace(" ", "");
			byte[] array = new byte[h.Length / 2];
			for (int i = 0; i < array.Length; i++)
			{
				array[i] = Convert.ToByte(h.Substring(i * 2, 2), 16);
			}
			return array;
		}

		// Token: 0x0600001B RID: 27 RVA: 0x00003058 File Offset: 0x00001258
		public static string ToStr(byte[] b, int len)
		{
			StringBuilder stringBuilder = new StringBuilder();
			for (int i = 0; i < len; i++)
			{
				stringBuilder.Append(b[i].ToString("X2"));
			}
			return stringBuilder.ToString();
		}

		// Token: 0x0600001C RID: 28 RVA: 0x000030A0 File Offset: 0x000012A0
		// IndexOf for hex text, only at byte boundaries (even positions). Plain IndexOf can match
		// across two bytes, e.g. "62F190" inside "...1 62 F1 90" shifted by one nibble.
		public static int Find(string hex, string pattern)
		{
			if (hex == null || string.IsNullOrEmpty(pattern)) { return -1; }
			int at = hex.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
			while (at >= 0 && (at & 1) == 1)
			{
				at = hex.IndexOf(pattern, at + 1, StringComparison.OrdinalIgnoreCase);
			}
			return at;
		}

		public static long U32(byte[] b, int off)
		{
			return (long)(((ulong)b[off] << 24 | (ulong)b[off + 1] << 16 | (ulong)b[off + 2] << 8 | (ulong)b[off + 3]) & 0xFFFFFFFFUL);
		}
	}
}
