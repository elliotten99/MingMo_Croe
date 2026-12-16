using System;

namespace MingMo.Core.People.Nature
{
    public static class CensusClosure
    {
        // Close the physical regional loss once. Identity attribution is a
        // separate question and cannot change this quantity.
        public static long CloseDeaths(long present, long births, long estimatedDeaths)
        {
            if (present < 0 || births < 0 || estimatedDeaths < 0)
                throw new ArgumentException("Mortality closure requires nonnegative resident and estimated counts.");
            return Math.Min(checked(present + births), estimatedDeaths);
        }
    }
}
