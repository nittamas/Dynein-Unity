#nullable enable

using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Dynein.Unity
{
    /// <summary>
    /// <para>
    /// Installs Unity's logger and scheduler into GraphHost automatically before scene loading or when
    /// editor scripts load. To replace them, set GraphHost.logger and scheduler after installation.
    /// </para>
    /// <para>
    /// Unity のロガー、スケジューラを起動時に GraphHost へ登録する。Player はシーン読み込み前、エディタはスクリプト読み込み時。差し替える場合は登録後に
    /// GraphHost.logger / scheduler を設定する。
    /// </para>
    /// </summary>
    public static class UnityGraphHost
    {
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Install()
        {
            GraphHost.logger = Logger.instance;
            GraphHost.scheduler = Scheduler.instance;
        }

        /// <summary>
        /// <para>
        /// Unity implementation of graph logging using Debug.Log methods.
        /// </para>
        /// <para>
        /// Debug.Log* へ出す。Log ノードの出力元グラフ名は灰色で後ろに付ける
        /// </para>
        /// </summary>
        public sealed class Logger : IGraphLogger
        {
            public static readonly Logger instance = new();

            public void Log(GraphLogLevel level, string message, string? graph = null, object? context = null)
            {
                var text = graph == null ? message : $"{message} <color=#888888>[{graph}]</color>";
                var target = context as UnityEngine.Object;
                switch (level)
                {
                    case GraphLogLevel.Warning: Debug.LogWarning(text, target); break;
                    case GraphLogLevel.Error: Debug.LogError(text, target); break;
                    default: Debug.Log(text, target); break;
                }
            }

            public void LogException(Exception exception, object? context = null)
                => Debug.LogException(exception, context as UnityEngine.Object);
        }

        /// <summary>
        /// <para>
        /// Unity scheduler using Update as the frame boundary, scaled deltaTime for game time and
        /// LastPostLateUpdate as Race's observation boundary.
        /// </para>
        /// <para>
        /// PlayerLoop の Update を「フレーム」、Time.deltaTime の積算(timeScale 適用)を「ゲーム時間」とする。 観測境界(Race)は
        /// LastPostLateUpdate(そのフレームの更新処理の後)
        /// </para>
        /// </summary>
        public sealed class Scheduler : IGraphScheduler
        {
            public static readonly Scheduler instance = new();

            public UniTask Delay(float seconds, CancellationToken cancel)
                => UniTask.Delay(TimeSpan.FromSeconds(seconds), DelayType.DeltaTime, PlayerLoopTiming.Update, cancel);

            public UniTask DelayFrame(int frames, CancellationToken cancel)
                => UniTask.DelayFrame(frames, PlayerLoopTiming.Update, cancel);

            public UniTask Yield(CancellationToken cancel)
                => UniTask.Yield(PlayerLoopTiming.Update, cancel);

            public UniTask EndOfFrame(CancellationToken cancel)
                => UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, cancel);
        }
    }
}
