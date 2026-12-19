using CADability.Actions;
using System.Collections.Concurrent;
using System.Threading;

namespace CADability.Tests
{
    /// <summary>
    /// The background tasks of <see cref="ConstructAction"/> (ShapeIt f1028d6). They used Thread.Abort, which throws a
    /// PlatformNotSupportedException on .NET Core and .NET 5+, to cancel a task, and they called the callback in the
    /// background thread, where it set the active object and changed input properties, which update UI controls. Now a
    /// task is cancelled cooperatively, its callback is posted to the SynchronizationContext of the thread that started it,
    /// and a callback with one parameter gets the result of the task.
    /// </summary>
    [TestClass]
    public class ConstructActionBackgroundTaskTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

        private class BackgroundAction : ConstructAction
        {
            public override string GetID() => "Test.BackgroundTask";
            public void Start(Func<int> work, Action<int> done) => StartBackgroundTask(work, done);
            public bool Active => IsBackgroundTaskActive;
            public void Cancel() => CancelBackgroundTask();
            public void Wait() => WaitForBackgroundTask();
        }

        /// <summary>
        /// A SynchronizationContext like that of a UI thread: posted callbacks wait in a queue until the test runs them.
        /// </summary>
        private class QueueContext : SynchronizationContext
        {
            public readonly BlockingCollection<(SendOrPostCallback callback, object state)> Posted = new BlockingCollection<(SendOrPostCallback, object)>();
            public override void Post(SendOrPostCallback d, object state) => Posted.Add((d, state));
            public void RunNext()
            {
                Assert.IsTrue(Posted.TryTake(out var item, Timeout), "a callback is posted to the context");
                item.callback(item.state);
            }
        }

        private static void WithContext(QueueContext context, System.Action body)
        {
            SynchronizationContext before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);
            try { body(); }
            finally { SynchronizationContext.SetSynchronizationContext(before); }
        }

        [TestMethod]
        public void TheCallbackRunsInTheContextOfTheStartingThreadWithTheResult()
        {
            QueueContext context = new QueueContext();
            BackgroundAction action = new BackgroundAction();
            int result = 0;
            int callbackThread = 0;
            WithContext(context, () => action.Start(() => 42, r => { result = r; callbackThread = Environment.CurrentManagedThreadId; }));

            context.RunNext();

            Assert.AreEqual(42, result);
            Assert.AreEqual(Environment.CurrentManagedThreadId, callbackThread, "the callback runs where the context runs it");
            Assert.IsFalse(action.Active);
        }

        [TestMethod]
        public void CancellingATaskDoesNotThrowAndSkipsItsCallback()
        {
            QueueContext context = new QueueContext();
            BackgroundAction action = new BackgroundAction();
            using ManualResetEventSlim release = new ManualResetEventSlim();
            using ManualResetEventSlim finished = new ManualResetEventSlim();
            bool called = false;
            WithContext(context, () => action.Start(() => { release.Wait(Timeout); finished.Set(); return 1; }, r => called = true));
            Assert.IsTrue(action.Active);

            action.Cancel(); // threw a PlatformNotSupportedException (Thread.Abort)

            Assert.IsFalse(action.Active);
            release.Set();
            Assert.IsTrue(finished.Wait(Timeout));
            Assert.IsFalse(context.Posted.TryTake(out _, TimeSpan.FromMilliseconds(500)), "a cancelled task posts no callback");
            Assert.IsFalse(called);
        }

        [TestMethod]
        public void WaitingForATaskCallsItsCallbackOnce()
        {
            QueueContext context = new QueueContext();
            BackgroundAction action = new BackgroundAction();
            int calls = 0, result = 0;
            WithContext(context, () => action.Start(() => 7, r => { ++calls; result = r; }));

            action.Wait();

            Assert.AreEqual(1, calls, "the callback is called when the task is waited for");
            Assert.AreEqual(7, result);
            Assert.IsFalse(action.Active);
            context.RunNext(); // the callback posted by the task does nothing any more
            Assert.AreEqual(1, calls);
        }

        [TestMethod]
        public void ASupersededTaskDoesNotCallItsCallback()
        {
            QueueContext context = new QueueContext();
            BackgroundAction action = new BackgroundAction();
            using ManualResetEventSlim release = new ManualResetEventSlim();
            using ManualResetEventSlim finished = new ManualResetEventSlim();
            List<int> results = new List<int>();
            WithContext(context, () =>
            {
                action.Start(() => { release.Wait(Timeout); finished.Set(); return 1; }, r => results.Add(r));
                action.Start(() => 2, r => results.Add(r)); // without cancelling the first one
            });

            context.RunNext();
            release.Set();
            Assert.IsTrue(finished.Wait(Timeout));
            Assert.IsFalse(context.Posted.TryTake(out _, TimeSpan.FromMilliseconds(500)), "the superseded task posts no callback");
            CollectionAssert.AreEqual(new[] { 2 }, results);
        }
    }
}
