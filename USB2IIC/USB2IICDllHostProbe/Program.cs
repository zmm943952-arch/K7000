using System;
using USB2IICDll;

namespace USB2IICDllHostProbe
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                Console.WriteLine(TestStandApi.GetScanTrace());
                Console.WriteLine("EnterAndCheckDebugMode=" + TestStandApi.EnterAndCheckDebugMode());
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
                return 1;
            }
        }
    }
}
