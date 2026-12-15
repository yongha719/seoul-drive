using System;

namespace SeoulDrive
{
    internal static class AllocationMeter
    {
        // Some Unity runtimes return zero even for a live allocation.
        // Check on the thread that runs the measurement.
        internal static bool Available()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var sample = new byte[8192];
            long after = GC.GetAllocatedBytesForCurrentThread();

            GC.KeepAlive(sample);

            return after - before >= sample.Length;
        }
    }
}
