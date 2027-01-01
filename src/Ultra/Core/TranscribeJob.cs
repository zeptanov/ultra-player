using System;
using System.Collections.Generic;
using System.Threading;

namespace Ultra.Core
{
    /// <summary>A background transcription job: lives independently of the dialog, survives closing the
    /// transcribe window and keeps its latest progress / partial text for reopening.</summary>
    internal sealed class TranscribeJob
    {
        public readonly string SourcePath;
        public readonly string Language;
        public readonly bool Paragraphs;
        public readonly DateTime StartedAt = DateTime.Now;
        internal readonly CancellationTokenSource Cts = new CancellationTokenSource();

        public string Stage = "Подготовка…";
        public string Detail = "";
        public int Percent = -1;
        public string PreviewText = "";
        public int Words;
        /// <summary>Snapshot of the words recognized so far (updated on the worker thread, read on the UI thread).</summary>
        public List<TranscribeWord> WordList;

        public bool Running = true;
        public bool CancelRequested;
        public bool Cancelled;
        public TranscribeResult Result;
        public string Error;

        public TranscribeJob(string sourcePath, string language, bool paragraphs)
        {
            SourcePath = sourcePath ?? "";
            Language = language ?? "auto";
            Paragraphs = paragraphs;
        }

        public string SourceName
        {
            get
            {
                try { return System.IO.Path.GetFileName(SourcePath); } catch { return SourcePath; }
            }
        }

        public TimeSpan Elapsed => DateTime.Now - StartedAt;

        /// <summary>Asks the worker to stop; the job finishes shortly with Cancelled = true.</summary>
        public void Cancel()
        {
            CancelRequested = true;
            try { Cts.Cancel(); } catch { }
        }
    }
}
