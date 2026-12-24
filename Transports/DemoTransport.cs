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
	// Token: 0x02000010 RID: 16
	internal class DemoTransport : ITransport
	{
		// Token: 0x1700000A RID: 10
		// (get) Token: 0x06000050 RID: 80 RVA: 0x00004544 File Offset: 0x00002744
		// (set) Token: 0x06000051 RID: 81 RVA: 0x0000455B File Offset: 0x0000275B
		public Action<string> Log { private get; set; }

		// Token: 0x1700000B RID: 11
		// (get) Token: 0x06000052 RID: 82 RVA: 0x00004564 File Offset: 0x00002764
		public bool IsOpen
		{
			get
			{
				return this.open;
			}
		}

		// Token: 0x06000053 RID: 83 RVA: 0x0000457C File Offset: 0x0000277C
		public string Open(string p)
		{
			this.open = true;
			return "";
		}

		// Token: 0x06000054 RID: 84 RVA: 0x0000459A File Offset: 0x0000279A
		public void Close()
		{
			this.open = false;
		}

		// Token: 0x06000055 RID: 85 RVA: 0x000045A4 File Offset: 0x000027A4
		public void SelectEcu(string tx, string rx)
		{
			this.at = tx;
		}

		// Token: 0x06000056 RID: 86 RVA: 0x000045A8 File Offset: 0x000027A8
		public string Send(string cmd, string[] tokens, int maxMs)
		{
			cmd = (cmd ?? "").ToUpper();
			string result, kept;
			// What was written is read back, or every write in Demo would look like a failed one.
			bool uds = cmd.StartsWith("2E") && cmd.Length > 6;
			if ((uds || (cmd.StartsWith("3B") && cmd.Length > 4)) && !cmd.StartsWith("2E2901"))
			{
				this.written[this.at + (uds ? "22" + cmd.Substring(2, 4) : "21" + cmd.Substring(2, 2))] = cmd.Substring(uds ? 6 : 4);
			}
			if (this.written.TryGetValue(this.at + cmd, out kept))
			{
				result = (cmd.StartsWith("22") ? "62" : "61") + cmd.Substring(2) + kept;
			}
			else if (cmd.StartsWith("1003"))
			{
				result = "5003";
			}
			else if (cmd.StartsWith("1001"))
			{
				result = "5001";
			}
			else if (cmd.StartsWith("3E"))
			{
				result = "7E00";
			}
			else if (cmd.StartsWith("2703"))
			{
				result = "670300000000";
			}
			else if (cmd.StartsWith("2704"))
			{
				result = "6704";
			}
			else if (cmd.StartsWith("2E") && cmd.Length >= 6)
			{
				result = "6E" + cmd.Substring(2, 4);
			}
			else if (cmd.StartsWith("21") && cmd.Length >= 4)
            {
                result = "61" + cmd.Substring(2, 2) + new string('0', 160);
            }
            else if (cmd.StartsWith("22") && cmd.Length >= 6)
			{
				result = "62" + cmd.Substring(2, 4) + new string('0', 160);
			}
			else if (cmd.StartsWith("19"))
			{
				result = "5902FF";
			}
			else if (cmd.StartsWith("14"))
			{
				result = "54";
			}
			else if (cmd.StartsWith("10C0"))
				{
					result = "50C0";
				}
				else if (cmd.StartsWith("1081"))
				{
					result = "5081";
				}
				else if (cmd.StartsWith("17"))
				{
					result = "5700";
				}
				else if (cmd.StartsWith("21") && cmd.Length >= 4)
				{
					result = "61" + cmd.Substring(2, 2) + new string('0', 512);
				}
				else if (cmd.StartsWith("3B") && cmd.Length >= 4)
				{
					result = "7B" + cmd.Substring(2, 2);
				}
				else
				{
					result = "";
				}
			return result;
		}

		// Token: 0x0400002D RID: 45
		private bool open = false;

		private string at = "";

		private readonly Dictionary<string, string> written = new Dictionary<string, string>();
	}
}
