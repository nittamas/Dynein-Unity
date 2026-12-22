#nullable enable

using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Dynein
{
    /// <summary>
    /// <para>
    /// Severity of a log message.
    /// </para>
    /// <para>
    /// ログの重要度(core-spec §9.1: 警告とエラーを区別して出せること)
    /// </para>
    /// </summary>
    public enum GraphLogLevel
    {
        Info,
        Warning,
        Error,
    }

    /// <summary>
    /// <para>
    /// Host primitive for logging graph messages and exceptions.
    /// </para>
    /// <para>
    /// ホストプリミティブ: ロガー(core-spec §4)
    /// </para>
    /// </summary>
    public interface IGraphLogger
    {
        /// <summary>Writes a graph diagnostic or user log message.</summary>
        /// <param name="level">Severity of the message.</param>
        /// <param name="message">Message to log.</param>
        /// <param name="graph">Name of the originating graph, if supplied; the host decides how to display it.</param>
        /// <param name="context">Optional host object, for example the Unity Console selection target.</param>
        void Log(GraphLogLevel level, string message, string? graph = null, object? context = null);

        void LogException(Exception exception, object? context = null);
    }

    /// <summary>
    /// <para>
    /// Host primitive for scheduling. A frame is one host update; game time respects that host's time
    /// scaling and pause. Each wait must throw OperationCanceledException on cancellation.
    /// </para>
    /// <para>
    /// ホストプリミティブ: スケジューラ(core-spec §4・§9.1)。 「フレーム」はホストの更新単位1回、「ゲーム時間」はその環境のタイムスケール・ポーズの影響を受ける時間。
    /// どの待機もキャンセルで OperationCanceledException を投げる
    /// </para>
    /// </summary>
    public interface IGraphScheduler
    {
        /// <summary>Waits for the specified duration in game time.</summary>
        UniTask Delay(float seconds, CancellationToken cancel);

        /// <summary>
        /// Waits for the specified number of updates and resumes in the update context. The caller ensures at
        /// least one frame.
        /// </summary>
        UniTask DelayFrame(int frames, CancellationToken cancel);

        /// <summary>Yields until the next update.</summary>
        UniTask Yield(CancellationToken cancel);

        /// <summary>
        /// <para>
        /// Waits for the observation boundary after the frame's updates finish. Race treats operations
        /// completed by the same boundary as tied.
        /// </para>
        /// <para>
        /// フレームの観測境界まで待つ(Race の勝者判定)。 そのフレームの更新処理がすべて終わった後の地点で、同じ境界までに終わったものを同順位として扱う
        /// </para>
        /// </summary>
        UniTask EndOfFrame(CancellationToken cancel);
    }

    /// <summary>
    /// <para>
    /// Host primitives used by the Core Runtime. Register implementations from the Platform Module at
    /// startup (UnityGraphHost in Unity). The default logger writes to System.Console; waiting without a
    /// registered scheduler throws InvalidOperationException.
    /// </para>
    /// <para>
    /// Core Runtime のホストプリミティブの差し込み口。起動時に Platform Module (Unity では UnityGraphHost)
    /// が登録する。ロガー未登録時は標準出力を使い、スケジューラ未登録のまま待機すると InvalidOperationException が発生する。
    /// </para>
    /// </summary>
    public static class GraphHost
    {
        static IGraphLogger? currentLogger;
        static IGraphScheduler? currentScheduler;

        public static IGraphLogger logger
        {
            get => currentLogger ??= new ConsoleGraphLogger();
            set => currentLogger = value;
        }

        public static IGraphScheduler scheduler
        {
            get => currentScheduler ?? throw new InvalidOperationException(
                "Dynein: No scheduler is registered. Set GraphHost.scheduler in the Platform Module (Dynein.Unity for Unity)");
            set => currentScheduler = value;
        }

        public static void Log(string message, string? graph = null, object? context = null)
            => logger.Log(GraphLogLevel.Info, message, graph, context);

        public static void LogWarning(string message, object? context = null)
            => logger.Log(GraphLogLevel.Warning, message, null, context);

        public static void LogError(string message, object? context = null)
            => logger.Log(GraphLogLevel.Error, message, null, context);

        public static void LogException(Exception exception, object? context = null)
            => logger.LogException(exception, context);
    }

    /// <summary>
    /// <para>
    /// Default logger writing to standard output, or standard error for warnings and errors.
    /// </para>
    /// <para>
    /// 未登録時のロガー。標準出力(警告・エラーは標準エラー)へ書く
    /// </para>
    /// </summary>
    public sealed class ConsoleGraphLogger : IGraphLogger
    {
        public void Log(GraphLogLevel level, string message, string? graph = null, object? context = null)
        {
            var text = graph == null ? message : $"{message} [{graph}]";
            if (level == GraphLogLevel.Info) Console.WriteLine(text);
            else Console.Error.WriteLine($"[{level}] {text}");
        }

        public void LogException(Exception exception, object? context = null) => Console.Error.WriteLine(exception);
    }
}
