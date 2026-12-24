// Reads one module again and again on a worker thread, for the windows that show live values. GPL-3.0.
using System;
using System.Collections.Generic;
using System.Threading;

namespace ZoneTool
{
	// What a window needs to know about its reader.
	internal interface ILiveReader
	{
		void Run();
		void Stop();
		bool Ended { get; }

		// Why it ended by itself; empty when it was stopped.
		string Reason { get; }
	}

	// Run() belongs on a worker thread. Everything else may be called from the window, which collects
	// the samples with Take().
	internal abstract class LiveReader<T> : ILiveReader
	{
		public const int KeepSamples = 50000;

		protected readonly ITransport Tr;
		protected readonly object Gate = new object();
		private readonly string tx, rx, closeCmd;
		private List<T> fresh = new List<T>();
		private volatile bool stop;
		private volatile bool ended;
		private string reason = "";
		public int PauseMs = 30;

		protected LiveReader(ITransport tr, string tx, string rx, string closeCmd)
		{
			this.Tr = tr;
			this.tx = tx;
			this.rx = rx;
			this.closeCmd = closeCmd;
		}

		public void Stop() { this.stop = true; }

		public bool Ended { get { return this.ended; } }

		public string Reason { get { lock (this.Gate) { return this.reason; } } }

		protected bool Stopping { get { return this.stop; } }

		public List<T> Take()
		{
			lock (this.Gate)
			{
				List<T> r = this.fresh;
				this.fresh = new List<T>();
				return r;
			}
		}

		protected void Add(T sample)
		{
			lock (this.Gate)
			{
				// Only if the window stopped collecting: never grow without end.
				if (this.fresh.Count >= KeepSamples) { this.fresh.Clear(); }
				this.fresh.Add(sample);
			}
		}

		protected bool OpenSession(string cmd, string ok, out string answer)
		{
			this.Tr.SelectEcu(this.tx, this.rx);
			answer = this.Tr.Send(cmd, null, 1200) ?? "";
			return Hex.Find(answer, ok) >= 0;
		}

		protected void Pause(int ms) { if (ms > 0) { Thread.Sleep(ms); } }

		// Reads until Stopping. Returns why it ended by itself, or "".
		protected abstract string Work();

		public void Run()
		{
			string why = "";
			try
			{
				why = this.Work();
			}
			catch (Exception ex)
			{
				why = Txt.F("Reading stopped: {0}", ex.Message);
			}
			finally
			{
				if (this.closeCmd.Length > 0) { try { this.Tr.Send(this.closeCmd, null, 300); } catch (Exception) { } }
				lock (this.Gate) { this.reason = why; }
				this.ended = true;
			}
		}
	}
}
