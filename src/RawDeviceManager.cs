using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

/// <summary>
/// 键盘设备拓扑：Raw Input 枚举硬件键盘 → 接口路径转 Device Instance ID → 沿 CfgMgr 祖先链分类
/// 内置 / 外接 / 虚拟，并维护热插拔快照供分流策略与托盘状态使用。
///
/// 分类逻辑全部收敛在纯函数 <see cref="ClassifyDevice"/> 与 <see cref="NormalizeDevicePath"/> 中，
/// 无物理外接设备也能完整单元测试；Win32 枚举失败时保留上一份快照，绝不把用户键盘误判成"不存在"。
/// </summary>
internal static class RawDeviceManager
{
    private const uint RIDI_DEVICENAME = 0x20000007;
    private const uint RIDI_DEVICEINFO = 0x2000000b;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const uint CM_LOCATE_DEVNODE_NORMAL = 0;
    private const int CR_SUCCESS = 0;
    private const int MaxAncestorDepth = 8;
    private const int DeviceIdBufferChars = 512;

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICELIST
    {
        public IntPtr hDevice;
        public uint dwType;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputDeviceList(IntPtr pRawInputDeviceList, ref uint puiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfoW(IntPtr hDevice, uint uiCommand, IntPtr pData, ref uint pcbSize);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint pdnDevInst, uint dnDevInst, uint ulFlags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint dnDevInst, StringBuilder buffer, uint bufferLen, uint ulFlags);

    internal sealed class DeviceInfo
    {
        public readonly IntPtr Handle;
        public readonly string RawName;
        public readonly string InstanceId;
        public readonly LockPolicy.RawKeyboardKind Kind;
        public readonly int KeyboardType;
        public readonly int KeyboardSubType;

        public DeviceInfo(IntPtr handle, string rawName, string instanceId,
            LockPolicy.RawKeyboardKind kind, int keyboardType, int keyboardSubType)
        {
            Handle = handle;
            RawName = rawName;
            InstanceId = instanceId;
            Kind = kind;
            KeyboardType = keyboardType;
            KeyboardSubType = keyboardSubType;
        }
    }

    private static readonly object refreshLock = new object();
    private static DeviceInfo[] devices = new DeviceInfo[0];
    private static Dictionary<IntPtr, LockPolicy.RawKeyboardKind> kindMap =
        new Dictionary<IntPtr, LockPolicy.RawKeyboardKind>();
    private static int builtInCount;
    private static int externalCount;
    private static int virtualCount;
    private static int unknownCount;

    /// <summary>设备拓扑发生增减或类别变化（在刷新线程上触发，订阅方自行封送 UI 线程）。</summary>
    public static event Action TopologyChanged;

    public static int BuiltInCount { get { return Volatile.Read(ref builtInCount); } }
    public static int ExternalCount { get { return Volatile.Read(ref externalCount); } }
    public static int VirtualCount { get { return Volatile.Read(ref virtualCount); } }
    public static int UnknownCount { get { return Volatile.Read(ref unknownCount); } }
    public static bool HasBuiltIn { get { return Volatile.Read(ref builtInCount) > 0; } }
    public static bool HasExternal { get { return Volatile.Read(ref externalCount) > 0; } }

    /// <summary>当前已知设备数量（快照长度）。</summary>
    public static int DeviceCount { get { return Volatile.Read(ref devices).Length; } }

    /// <summary>
    /// 按配置模式、当前拓扑与输入后端能力解析实际生效范围。
    /// 免驱动模式无法区分物理键盘来源，必须强制「全部键盘」，绝不制造只锁某类的假象。
    /// </summary>
    public static LockPolicy.LockScope ResolveEffectiveScope(LockPolicy.LockMode mode, bool perDeviceRoutingAvailable)
    {
        return LockPolicy.ResolveEffectiveScope(mode, HasBuiltIn, HasExternal, perDeviceRoutingAvailable);
    }

    /// <summary>热路径查询：设备句柄对应的键盘类别；未登记返回 Unknown，绝不分配。</summary>
    public static LockPolicy.RawKeyboardKind GetKind(IntPtr device)
    {
        if (device == IntPtr.Zero)
            return LockPolicy.RawKeyboardKind.Unknown;

        Dictionary<IntPtr, LockPolicy.RawKeyboardKind> map = Volatile.Read(ref kindMap);
        LockPolicy.RawKeyboardKind kind;
        if (map != null && map.TryGetValue(device, out kind))
            return kind;
        return LockPolicy.RawKeyboardKind.Unknown;
    }

    /// <summary>
    /// 重新枚举键盘拓扑。枚举失败时保留旧快照并返回 false；成功时原子发布新快照。
    /// 不在钩子回调里调用：由启动流程、热插拔事件或托盘刷新触发。
    /// </summary>
    public static bool Refresh()
    {
        DeviceInfo[] found;
        Dictionary<IntPtr, LockPolicy.RawKeyboardKind> map;
        int builtIn = 0, external = 0, virt = 0, unknown = 0;

        lock (refreshLock)
        {
            try
            {
                found = EnumerateKeyboards();
                if (found == null)
                    return false;
            }
            catch (Exception)
            {
                return false;
            }

            map = new Dictionary<IntPtr, LockPolicy.RawKeyboardKind>(found.Length);
            for (int i = 0; i < found.Length; i++)
            {
                map[found[i].Handle] = found[i].Kind;
                switch (found[i].Kind)
                {
                    case LockPolicy.RawKeyboardKind.BuiltIn:
                        builtIn++;
                        break;
                    case LockPolicy.RawKeyboardKind.External:
                        external++;
                        break;
                    case LockPolicy.RawKeyboardKind.Virtual:
                        virt++;
                        break;
                    default:
                        unknown++;
                        break;
                }
            }

            // externalCount 存的是"外接 + 虚拟"合并值，比较时也要用合并值，否则有虚拟键盘时每次刷新都误报变更。
            int externalTotal = external + virt;
            bool changed = found.Length != devices.Length
                || builtIn != builtInCount
                || externalTotal != externalCount
                || virt != virtualCount
                || unknown != unknownCount;

            devices = found;
            Volatile.Write(ref kindMap, map);
            Volatile.Write(ref builtInCount, builtIn);
            // 虚拟键盘与外接键盘同等待遇：Auto 判定只看"有没有可放行的外部输入源"。
            Volatile.Write(ref externalCount, externalTotal);
            Volatile.Write(ref virtualCount, virt);
            Volatile.Write(ref unknownCount, unknown);

            if (!changed)
                return true;
        }

        RaiseTopologyChanged();
        return true;
    }

    /// <summary>当前快照的只读副本（元素不可变；数组本身发布后不再修改）。</summary>
    internal static DeviceInfo[] GetSnapshot()
    {
        return Volatile.Read(ref devices);
    }

    /// <summary>
    /// 纯函数：根据接口路径、祖先 Device ID 链与键盘类型判断设备类别。
    /// 判定顺序：虚拟 → 蓝牙 → USB → 内置 ACPI/I2C/PS2 → HID VID 兜底 → Unknown。
    /// USB/蓝牙必须优先于 ACPI：外接键盘的祖先链同样会爬到 ACPI\PNP0A08 这样的 PCIe 根桥。
    /// </summary>
    internal static LockPolicy.RawKeyboardKind ClassifyDevice(
        string rawDeviceName, string[] ancestorDeviceIds, int keyboardType, int keyboardSubType)
    {
        string raw = NormalizeDevicePath(rawDeviceName);

        if (ChainContains(raw, ancestorDeviceIds, "RDP_KBD")
            || ChainContains(raw, ancestorDeviceIds, "VID_0000")
            || ChainContains(raw, ancestorDeviceIds, "VIRTUAL")
            || ChainContains(raw, ancestorDeviceIds, "VMBUS")
            || ChainContains(raw, ancestorDeviceIds, "VMWARE")
            || ChainContains(raw, ancestorDeviceIds, "VBOX"))
            return LockPolicy.RawKeyboardKind.Virtual;

        if (ChainContains(raw, ancestorDeviceIds, "BTHENUM")
            || ChainContains(raw, ancestorDeviceIds, "BTHLEDEVICE")
            || ChainContains(raw, ancestorDeviceIds, "BTHHFENUM")
            || ChainContains(raw, ancestorDeviceIds, "BTH\\")
            || ChainContains(raw, ancestorDeviceIds, "HID\\{00001812-"))
            return LockPolicy.RawKeyboardKind.External;

        if (ChainContains(raw, ancestorDeviceIds, "USB\\")
            || ChainContains(raw, ancestorDeviceIds, "USBSTOR"))
            return LockPolicy.RawKeyboardKind.External;

        if (ChainContains(raw, ancestorDeviceIds, "ACPI\\")
            || ChainContains(raw, ancestorDeviceIds, "PNP03")
            || ChainContains(raw, ancestorDeviceIds, "I8042PRT")
            || ChainContains(raw, ancestorDeviceIds, "HID\\MSFT")
            || ChainContains(raw, ancestorDeviceIds, "HID\\INT")
            || ChainContains(raw, ancestorDeviceIds, "HID\\ITE")
            || ChainContains(raw, ancestorDeviceIds, "HID\\SYNA")
            || ChainContains(raw, ancestorDeviceIds, "HID\\SYN")
            || ChainContains(raw, ancestorDeviceIds, "HID\\ELAN")
            || ChainContains(raw, ancestorDeviceIds, "HID\\ALPS"))
            return LockPolicy.RawKeyboardKind.BuiltIn;

        // 没有 USB/蓝牙祖先、也不是 ACPI 内置：仍带 VID 的 HID 键盘按外接处理，
        // 避免把用户唯一的外接主键盘误锁死（牺牲少量内置判定精度，换取可用性安全）。
        if (ChainContains(raw, ancestorDeviceIds, "HID\\VID_"))
            return LockPolicy.RawKeyboardKind.External;

        // keyboardType / keyboardSubType 仅作诊断与未来扩展：现有 Win32 取值无法可靠区分
        // "笔记本内置 PS/2" 与 "台式机 PS/2 外接"，不据此武断归类，统一回退 Unknown。
        return LockPolicy.RawKeyboardKind.Unknown;
    }

    /// <summary>
    /// 把 Raw Input 接口路径规范化为 Device Instance ID：
    /// <c>\\?\ACPI#PNP0303#4&amp;1a2b3c&amp;0#{884b96c3-...}</c> → <c>ACPI\PNP0303\4&amp;1a2b3c&amp;0</c>。
    /// 去掉 \\?\ 前缀、末尾 #{GUID} 与结尾分隔符。
    /// </summary>
    internal static string NormalizeDevicePath(string deviceName)
    {
        if (string.IsNullOrEmpty(deviceName))
            return string.Empty;

        string value = deviceName.Trim();
        if (value.StartsWith(@"\\?\", StringComparison.Ordinal))
            value = value.Substring(4);

        int guid = value.LastIndexOf("#{", StringComparison.Ordinal);
        if (guid >= 0)
            value = value.Substring(0, guid);

        value = value.Replace('#', '\\');
        return value.TrimEnd('\\');
    }

    /// <summary>
    /// 纯函数：把 Interception 驱动返回的硬件 ID 归类为内置 / 外接 / 虚拟 / 未知。
    ///
    /// 驱动层只给硬件 ID（例如 <c>ACPI\HPQ8002</c>、<c>HID\VID_046D&amp;PID_C332&amp;REV_...&amp;MI_00</c>、
    /// <c>HID\{00001812-...}_Dev_VID&amp;...&amp;PID_...</c>），不带设备实例后缀。优先在 Raw Input 快照里
    /// 找到同一物理设备并复用它的完整祖先链结论；找不到时再退回纯字符串分类。
    /// </summary>
    internal static LockPolicy.RawKeyboardKind ClassifyHardwareId(string hardwareId, DeviceInfo[] snapshot)
    {
        string normalized = NormalizeDevicePath(hardwareId).Trim();
        if (normalized.Length == 0)
            return LockPolicy.RawKeyboardKind.Unknown;

        if (snapshot != null)
        {
            for (int i = 0; i < snapshot.Length; i++)
            {
                DeviceInfo info = snapshot[i];
                if (info == null)
                    continue;

                string instanceId = NormalizeDevicePath(info.InstanceId).Trim();
                if (instanceId.Length == 0)
                    continue;

                if (IsSamePhysicalDevice(instanceId, normalized))
                    return info.Kind;
            }
        }

        return ClassifyDevice(normalized, null, 0, 0);
    }

    /// <summary>
    /// 判断快照里的设备实例 ID 与驱动硬件 ID 是否指向同一块物理键盘。
    /// 依次尝试：前缀包含、蓝牙 LE GATT 服务 + 同一 VID/PID、同一 VID/PID + 同一接口段。
    /// 内置厂商前缀（MSFT/INT/ITE/SYNA/ELAN/ALPS）不参与 VID/PID 弱匹配，避免把内置键盘认成外接。
    /// </summary>
    private static bool IsSamePhysicalDevice(string instanceId, string hardwareId)
    {
        if (instanceId.StartsWith(hardwareId, StringComparison.OrdinalIgnoreCase)
            || hardwareId.StartsWith(instanceId, StringComparison.OrdinalIgnoreCase))
            return true;

        bool blePair = IsBleServicePath(instanceId) && IsBleServicePath(hardwareId);
        if (blePair)
        {
            string instanceVidPid;
            string hardwareVidPid;
            if (TryExtractVidPid(instanceId, out instanceVidPid)
                && TryExtractVidPid(hardwareId, out hardwareVidPid)
                && string.Equals(instanceVidPid, hardwareVidPid, StringComparison.OrdinalIgnoreCase))
                return true;

            // 无 VID/PID 的裸 GATT 路径：同一服务前缀已经在前面的 StartsWith 分支覆盖；
            // 走到这里说明设备身份不足以确认，宁可回退纯字符串分类。
            return false;
        }

        if (IsBuiltInVendorPath(instanceId) != IsBuiltInVendorPath(hardwareId))
            return false;

        string leftVidPid;
        string rightVidPid;
        if (!TryExtractVidPid(instanceId, out leftVidPid)
            || !TryExtractVidPid(hardwareId, out rightVidPid)
            || !string.Equals(leftVidPid, rightVidPid, StringComparison.OrdinalIgnoreCase))
            return false;

        string leftInterface = ExtractInterfaceSegment(instanceId);
        string rightInterface = ExtractInterfaceSegment(hardwareId);
        return leftInterface.Length == 0
            || rightInterface.Length == 0
            || string.Equals(leftInterface, rightInterface, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBleServicePath(string path)
    {
        return path.IndexOf("HID\\{00001812-", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("BTHLEDEVICE", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool IsBuiltInVendorPath(string path)
    {
        return path.IndexOf("HID\\MSFT", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("HID\\INT", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("HID\\ITE", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("HID\\SYNA", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("HID\\SYN", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("HID\\ELAN", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("HID\\ALPS", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool TryExtractVidPid(string path, out string token)
    {
        token = null;
        int vid = path.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
        if (vid < 0)
            return false;

        int pid = path.IndexOf("PID_", vid, StringComparison.OrdinalIgnoreCase);
        if (pid < 0)
            return false;

        int end = pid + 4;
        while (end < path.Length && IsHexDigit(path[end]))
            end++;

        int vidEnd = vid + 4;
        while (vidEnd < path.Length && IsHexDigit(path[vidEnd]))
            vidEnd++;
        if (vidEnd - vid != 8) // "VID_" + 4 位十六进制
            return false;

        token = path.Substring(vid, end - vid);
        return true;
    }

    private static string ExtractInterfaceSegment(string path)
    {
        int mi = path.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase);
        if (mi < 0)
            return string.Empty;

        int end = mi + 4;
        while (end < path.Length && IsHexDigit(path[end]))
            end++;
        return path.Substring(mi, end - mi);
    }

    private static bool IsHexDigit(char c)
    {
        return (c >= '0' && c <= '9')
            || (c >= 'a' && c <= 'f')
            || (c >= 'A' && c <= 'F');
    }

    private static bool ChainContains(string raw, string[] ancestors, string needle)
    {
        if (!string.IsNullOrEmpty(raw) && raw.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        if (ancestors == null)
            return false;

        for (int i = 0; i < ancestors.Length; i++)
        {
            string id = NormalizeDevicePath(ancestors[i]);
            if (!string.IsNullOrEmpty(id) && id.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    private static DeviceInfo[] EnumerateKeyboards()
    {
        List<DeviceInfo> result = new List<DeviceInfo>(4);

        uint itemSize = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
        uint count = 0;
        uint probe = GetRawInputDeviceList(IntPtr.Zero, ref count, itemSize);
        if (probe == unchecked((uint)-1))
            return null;
        if (count == 0)
            return result.ToArray();

        IntPtr list = Marshal.AllocHGlobal(unchecked((int)(count * itemSize)));
        try
        {
            uint actual = count;
            uint read = GetRawInputDeviceList(list, ref actual, itemSize);
            if (read == unchecked((uint)-1))
                return null;

            int total = unchecked((int)actual);
            for (int i = 0; i < total; i++)
            {
                IntPtr item = new IntPtr(list.ToInt64() + i * itemSize);
                RAWINPUTDEVICELIST entry = (RAWINPUTDEVICELIST)Marshal.PtrToStructure(item, typeof(RAWINPUTDEVICELIST));
                if (entry.dwType != RIM_TYPEKEYBOARD)
                    continue;

                string rawName = ReadDeviceName(entry.hDevice);
                int keyboardType, keyboardSubType;
                ReadDeviceInfo(entry.hDevice, out keyboardType, out keyboardSubType);

                string instanceId = NormalizeDevicePath(rawName);
                string[] ancestors = ReadAncestors(instanceId);
                LockPolicy.RawKeyboardKind kind = ClassifyDevice(rawName, ancestors, keyboardType, keyboardSubType);

                result.Add(new DeviceInfo(entry.hDevice, rawName, instanceId, kind, keyboardType, keyboardSubType));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(list);
        }

        return result.ToArray();
    }

    private static string ReadDeviceName(IntPtr device)
    {
        uint chars = 0;
        uint probe = GetRawInputDeviceInfoW(device, RIDI_DEVICENAME, IntPtr.Zero, ref chars);
        if (probe == unchecked((uint)-1) || chars == 0 || chars > 4096)
            return string.Empty;

        IntPtr buffer = Marshal.AllocHGlobal(unchecked((int)chars) * 2);
        try
        {
            uint size = chars;
            uint written = GetRawInputDeviceInfoW(device, RIDI_DEVICENAME, buffer, ref size);
            if (written == unchecked((uint)-1))
                return string.Empty;
            return Marshal.PtrToStringUni(buffer) ?? string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void ReadDeviceInfo(IntPtr device, out int keyboardType, out int keyboardSubType)
    {
        keyboardType = 0;
        keyboardSubType = 0;

        // RID_DEVICE_INFO 真实布局（Win32）：
        //   cbSize @0 (DWORD) = 32、dwType @4、keyboard.dwType @8、keyboard.dwSubType @12。
        // 旧实现只读 offset 4/8，会把 dwType 当键盘类型、把键盘类型当子类型。
        const int RidDeviceInfoSize = 32;
        IntPtr buffer = Marshal.AllocHGlobal(RidDeviceInfoSize);
        try
        {
            for (int i = 0; i < RidDeviceInfoSize / 4; i++)
                Marshal.WriteInt32(buffer, i * 4, 0);
            Marshal.WriteInt32(buffer, 0, RidDeviceInfoSize); // cbSize

            uint size = RidDeviceInfoSize;
            uint written = GetRawInputDeviceInfoW(device, RIDI_DEVICEINFO, buffer, ref size);
            if (written == unchecked((uint)-1) || written < RidDeviceInfoSize)
                return;

            keyboardType = Marshal.ReadInt32(buffer, 8);
            keyboardSubType = Marshal.ReadInt32(buffer, 12);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string[] ReadAncestors(string instanceId)
    {
        if (string.IsNullOrEmpty(instanceId))
            return new string[0];

        uint devInst;
        if (CM_Locate_DevNodeW(out devInst, instanceId, CM_LOCATE_DEVNODE_NORMAL) != CR_SUCCESS)
            return new string[0];

        List<string> chain = new List<string>(MaxAncestorDepth);
        StringBuilder buffer = new StringBuilder(DeviceIdBufferChars);

        for (int depth = 0; depth < MaxAncestorDepth; depth++)
        {
            uint parent;
            if (CM_Get_Parent(out parent, devInst, 0) != CR_SUCCESS)
                break;

            buffer.Length = 0;
            if (CM_Get_Device_IDW(parent, buffer, DeviceIdBufferChars, 0) != CR_SUCCESS)
                break;

            chain.Add(buffer.ToString());
            devInst = parent;
        }

        return chain.ToArray();
    }

    private static void RaiseTopologyChanged()
    {
        Action handler = TopologyChanged;
        if (handler == null)
            return;
        try
        {
            handler();
        }
        catch
        {
        }
    }
}
