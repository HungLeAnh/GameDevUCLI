using System;
using System.Collections.Concurrent;
using System.Threading;
using UnityEditor;
using Debug = UnityEngine.Debug;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// The bridge's one FIFO queue to the Editor's main thread. Any thread may <see cref="Post"/>; the work runs in
    /// post order on the main thread. Each post asks the SynchronizationContext captured at load to drain now and
    /// nudges the player loop with <see cref="EditorApplication.QueuePlayerLoopUpdate"/>, so work runs while the
    /// Editor is unfocused or minimised; <see cref="EditorApplication.update"/> drains the same queue as a fallback.
    /// Nothing ever waits on the main thread: an empty queue drains to nothing.
    /// </summary>
    internal sealed class BridgeMainThread
    {
        private readonly ConcurrentQueue<Action> _work = new ConcurrentQueue<Action>();
        private readonly SynchronizationContext _context;
        private bool _isDraining; // main thread only

        /// <param name="context">The main thread's context (null: only <see cref="DrainFromUpdate"/> runs the work).</param>
        public BridgeMainThread(SynchronizationContext context)
        {
            _context = context;
        }

        /// <summary>Main thread, once per domain: drains from <see cref="EditorApplication.update"/> too.</summary>
        public void Init()
        {
            EditorApplication.update -= DrainFromUpdate;
            EditorApplication.update += DrainFromUpdate;
        }

        /// <summary>Any thread: queues <paramref name="work"/> and asks the main thread to drain soon.</summary>
        public void Post(Action work)
        {
            _work.Enqueue(work);
            NudgePlayerLoop();
            _context?.Post(_ => DrainFromUpdate(), null);
        }

        /// <summary>
        /// Main thread: runs everything queued, in order. A work item that throws is logged and the rest still run.
        /// Called again from inside a work item (a handler that pumps the Editor loop), it runs nothing, so no item
        /// ever runs ahead of the one before it.
        /// </summary>
        public void DrainFromUpdate()
        {
            if (_isDraining) return;
            _isDraining = true;
            try
            {
                while (_work.TryDequeue(out var work)) RunIsolated(work);
            }
            finally
            {
                _isDraining = false;
            }
        }

        private static void RunIsolated(Action work)
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private static void NudgePlayerLoop()
        {
            try
            {
                EditorApplication.QueuePlayerLoopUpdate();
            }
            catch (Exception)
            {
                // a nudge only: the posted callback and the update fallback still drain the queue
            }
        }
    }
}
