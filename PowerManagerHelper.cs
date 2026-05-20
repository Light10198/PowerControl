using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PowerControl
{
    public class PowerPlan
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; }
    }

    public static class PowerManagerHelper
    {
        // ==========================================
        // 1. LEGACY POWER PLAN APIS
        // ==========================================
        private const uint ACCESS_SCHEME = 16;

        [DllImport("powrprof.dll")]
        private static extern uint PowerEnumerate(IntPtr RootPowerKey, IntPtr SchemeGuid, IntPtr SubGroupOfPowerSettingGuid, uint AcessFlags, uint Index, ref Guid Buffer, ref uint BufferSize);

        [DllImport("powrprof.dll", CharSet = CharSet.Unicode)]
        private static extern uint PowerReadFriendlyName(IntPtr RootPowerKey, ref Guid SchemeGuid, IntPtr SubGroupOfPowerSettingGuid, IntPtr PowerSettingGuid, IntPtr Buffer, ref uint BufferSize);

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr UserRootPowerKey, out IntPtr ActivePolicyGuid);

        [DllImport("powrprof.dll")]
        private static extern uint PowerSetActiveScheme(IntPtr UserRootPowerKey, ref Guid SchemeGuid);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        // ==========================================
        // 2. MODERN WINDOWS 11 OVERLAY APIS
        // ==========================================
        public static readonly Guid OverlayBetterBattery = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        public static readonly Guid OverlayBalanced = Guid.Empty; // Balanced is intentionally all zeros
        public static readonly Guid OverlayBetterPerformance = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

        [DllImport("powrprof.dll")]
        public static extern uint PowerSetActiveOverlayScheme(ref Guid OverlaySchemeGuid);

        [DllImport("powrprof.dll")]
        public static extern uint PowerGetEffectiveOverlayScheme(out Guid EffectiveOverlayGuid);

        [DllImport("kernel32.dll")]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        // ==========================================
        // 3. HELPER METHODS
        // ==========================================
        public static List<PowerPlan> GetPowerPlans()
        {
            var plans = new List<PowerPlan>();
            uint index = 0;
            uint bufferSize = (uint)Marshal.SizeOf(typeof(Guid));
            Guid buffer = Guid.Empty;

            // Get the currently active power plan GUID
            Guid activeGuid = Guid.Empty;
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr pActiveGuid) == 0)
            {
                activeGuid = Marshal.PtrToStructure<Guid>(pActiveGuid);
                LocalFree(pActiveGuid); // Prevent memory leaks
            }

            // Loop through all available power plans
            while (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ACCESS_SCHEME, index, ref buffer, ref bufferSize) == 0)
            {
                Guid schemeGuid = buffer;

                // Get the friendly name of the power plan
                uint nameSize = 0;
                PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref nameSize);

                IntPtr namePtr = Marshal.AllocHGlobal((int)nameSize);
                PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, namePtr, ref nameSize);

                string? name = Marshal.PtrToStringUni(namePtr);
                Marshal.FreeHGlobal(namePtr);

                plans.Add(new PowerPlan
                {
                    Id = schemeGuid,
                    Name = name ?? "Unknown Plan",
                    IsActive = (schemeGuid == activeGuid)
                });

                index++;
                bufferSize = (uint)Marshal.SizeOf(typeof(Guid));
            }

            return plans;
        }

        public static void SetActivePowerPlan(Guid planId)
        {
            PowerSetActiveScheme(IntPtr.Zero, ref planId);
        }
    }
}