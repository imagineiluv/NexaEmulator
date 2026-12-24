using System;
using System.Diagnostics;

namespace NexaOps.Common
{
    /// <summary>프로그램이 삼킨 예외나 경고 하나.</summary>
    public sealed class AppLogEventArgs : EventArgs
    {
        public AppLogEventArgs(string source, string message, Exception? exception)
        {
            Source = source;
            Message = message;
            Exception = exception;
            Timestamp = DateTimeOffset.Now;
        }

        /// <summary>어디서 났는지(예: "장치 EQ01_PLC 쓰기 알림 처리기").</summary>
        public string Source { get; }

        public string Message { get; }

        public Exception? Exception { get; }

        public DateTimeOffset Timestamp { get; }

        public override string ToString() => Source + ": " + Message;
    }

    /// <summary>
    /// 통신이나 실행을 멈추지 않으려고 삼킨 예외를 남기는 곳. Trace로 내보내고 <see cref="Logged"/>로 알린다
    /// (화면은 받아서 기록·로그 파일에 남긴다). 받는 쪽의 예외는 다시 알리지 않고 Trace에만 남긴다.
    /// </summary>
    public static class AppLog
    {
        public static event EventHandler<AppLogEventArgs>? Logged;

        /// <summary>이벤트 처리기 하나가 예외를 냈다.</summary>
        public static void HandlerFailed(string source, Exception exception)
        {
            if (exception is null) throw new ArgumentNullException(nameof(exception));
            Write(new AppLogEventArgs(source, exception.GetType().Name + ": " + exception.Message, exception));
        }

        public static void Warning(string source, string message) => Write(new AppLogEventArgs(source, message, null));

        private static void Write(AppLogEventArgs entry)
        {
            Trace.TraceWarning("{0}", entry);
            var handler = Logged;
            if (handler is null) return;
            foreach (var single in handler.GetInvocationList())
            {
                try
                {
                    ((EventHandler<AppLogEventArgs>)single)(null, entry);
                }
                catch (Exception ex)
                {
                    Trace.TraceError("기록 처리기 예외 {0}: {1}", ex.GetType().Name, ex.Message);
                }
            }
        }
    }
}
