using System.Collections.Generic;

namespace BatteryHub
{
    public interface IBatteryProvider
    {
        string Name { get; }
        void Collect(List<HidDeviceInfo> hidDevices, List<BatteryDevice> results, List<string> diagnostics);
    }
}
