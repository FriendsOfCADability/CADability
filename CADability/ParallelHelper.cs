using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace CADability
{
    /// <summary>
    /// Helper for code running in parallel: <see cref="LockMultipleObjects"/> acquires the monitors of several objects and releases
    /// them when the returned object is disposed. All callers must pass the objects in the same order (e.g. sorted by an id),
    /// because the locks are taken in the given order and no deadlock avoidance is done. Used when the faces of a STEP file are
    /// built in parallel. Internal helper, not an entry point of the API.
    /// </summary>
    internal class ParallelHelper
    {
#if DEBUG
        //private static string lmfa = ""; // to have an object to lock access to maxFailedAttempts
        //static int maxFailedAttempts = 0;
        static HashSet<string> debug = new HashSet<string>();
#endif
        class LockMultiple : IDisposable
        {
            readonly object[] lockedObjects;
#if DEBUG
            readonly string lockdbg; // only for the debug list of held locks
#endif
            //            public LockMultiple(params object[] toLock)
            //            {
            //                lockedObjects = (object[])toLock.Clone();
            //                int waitFor = -1;
            //                int failedAttempts = 0;
            //                bool success = false;
            //                do
            //                {
            //                    success = true;
            //                    if (waitFor >= 0) Monitor.Enter(toLock[waitFor]); // wait for the object, which was blocked in the previous attempt
            //                    for (int i = 0; i < toLock.Length; i++)
            //                    {
            //                        if (i == waitFor) continue; // already locked
            //                        bool locked = false;
            //                        Monitor.TryEnter(toLock[i], ref locked);
            //                        if (!locked)
            //                        {   // object i cannot immediately been locked, unlock all other objects and wait for object i
            //                            for (int j = 0; j < i; j++)
            //                            {
            //                                Monitor.Exit(toLock[j]);
            //                            }
            //                            if (waitFor >= 0) Monitor.Exit(toLock[waitFor]);
            //                            waitFor = i;
            //                            success = false;
            //                            if (failedAttempts > 0)
            //                            {
            //                                Random rnd = new Random();
            //                                Thread.Sleep(rnd.Next(failedAttempts * 2)); // 
            //                            }
            //                            ++failedAttempts;
            //#if DEBUG
            //                            lock (lmfa)
            //                            {
            //                                maxFailedAttempts = Math.Max(maxFailedAttempts, failedAttempts);
            //                            }
            //#endif
            //                            break;
            //                        }
            //                    }
            //                } while (!success);
            //            }
            public LockMultiple(params object[] toLock)
            {   // very simple approach, assuming the objects are sorted.
                // There is following deadlock scenario: object A needs exclusive access to object 1, 2 and 3 and object B needs exclusive access to object 2, 1 and 4
                // then A locks 1 and B locks 2, then A waits for 2 and B waits for 1 to get unlocked.
                // But when the objects are sorted, such a deadlock cannot happen (whatever sorting mechanism is used, as long as it is the same for both A and B)
                if (toLock != null)
                {
                    lockedObjects = (object[])toLock.Clone();
#if DEBUG
                    StringBuilder sb = new StringBuilder("locking: ");
                    for (int i = 0; i < lockedObjects.Length; i++)
                    {
                        if (lockedObjects[i] is StepEdgeDescriptor.Locker locker)
                        {
                            sb.Append(locker.original.id.ToString() + " ");
                        }
                    }
                    lockdbg = sb.ToString();
                    lock (debug) debug.Add(lockdbg);
#endif
                    for (int i = 0; i < lockedObjects.Length; i++)
                    {
                        Monitor.Enter(lockedObjects[i]);
                    }
#if DEBUG
                    lock (debug)
                    {
                        debug.Remove(lockdbg);
                        sb.Replace("locking", "locked");
                        lockdbg = sb.ToString();
                        debug.Add(lockdbg);
                    }
#endif
                }
            }
            public void Dispose()
            {
                if (lockedObjects != null)
                {
                    for (int i = 0; i < lockedObjects.Length; i++)
                    {
                        Monitor.Exit(lockedObjects[i]);
                    }
#if DEBUG
                    lock (debug) debug.Remove(lockdbg);
#endif
                }
            }
        }
        static public IDisposable LockMultipleObjects(params object[] toLock)
        {
            return new LockMultiple(toLock);
        }
    }
}
