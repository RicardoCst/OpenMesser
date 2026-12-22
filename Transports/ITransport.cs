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
	// Token: 0x0200000B RID: 11
	internal interface ITransport
	{
		// Token: 0x17000002 RID: 2
		// (set) Token: 0x0600001D RID: 29
		Action<string> Log { set; }

		// Token: 0x17000003 RID: 3
		// (get) Token: 0x0600001E RID: 30
		bool IsOpen { get; }

		// Token: 0x0600001F RID: 31
		string Open(string portOrNull);

		// Token: 0x06000020 RID: 32
		void Close();

		// Token: 0x06000021 RID: 33
		void SelectEcu(string tx, string rx);

		// Token: 0x06000022 RID: 34
		string Send(string cmdHex, string[] tokens, int maxMs);
	}
	// Token: 0x0200000C RID: 12
	internal interface ISniffer
	{
		// Token: 0x06000023 RID: 35
		string SniffStart(int idA, int idB);

		// Token: 0x06000024 RID: 36
		List<string> SniffCollect(int ms);

		// Token: 0x06000025 RID: 37
		void SniffStop();
	}
}
