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

    /// <summary>按配置模式与当前拓扑解析实际生效范围。</summary>
    public static LockPolicy.LockScope ResolveEffectiveScope(LockPolicy.LockMode mode)
    {
        return LockPolicy.ResolveScope(mode, HasBuiltIn, HasExternal);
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
            || ChainContains(raw, ancestorDeviceIds, "BTH\\"))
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

/// <summary>
/// WM_INPUT 环形队列：钩子线程在每次按键回调里把已排队的原始键盘事件压入，
/// 再按 (扫描码/虚拟键, 按下/抬起) 在最近 40ms 窗口内匹配出设备类别。
/// 固定容量、结构体数组、零堆分配；找不到时回退 Unknown（策略按外接放行，不锁死主键盘）。
/// </summary>
internal sealed class RawEventRing
{
    public const int Capacity = 32;

    private struct Slot
    {
        public int VKey;
        public int MakeCode;
        public bool IsUp;
        public LockPolicy.RawKeyboardKind Kind;
        public uint TimestampMs;
        public uint Sequence;
    }

    private readonly Slot[] slots = new Slot[Capacity];
    private int head;
    private uint sequence;

    public void Clear()
    {
        Array.Clear(slots, 0, slots.Length);
        head = 0;
        sequence = 0;
    }

    public void Push(int vk, int makeCode, bool isUp, LockPolicy.RawKeyboardKind kind, uint time)
    {
        sequence++;
        Slot slot = new Slot();
        slot.VKey = vk;
        slot.MakeCode = makeCode;
        slot.IsUp = isUp;
        slot.Kind = kind;
        slot.TimestampMs = time;
        slot.Sequence = sequence;
        slots[head] = slot;
        head = (head + 1) % Capacity;
    }

    /// <summary>
    /// 在最近 windowMs 内查找与本次钩子事件匹配的原始事件。优先 vk+扫描码精确匹配；
    /// IME 会把 vk 改成 VK_PROCESSKEY(0xE5)，此时退化为扫描码匹配。返回最新的一条。
    /// </summary>
    public LockPolicy.RawKeyboardKind Find(int vk, int scanCode, bool isUp, uint now, uint windowMs)
    {
        LockPolicy.RawKeyboardKind kind;
        TryFind(vk, scanCode, isUp, now, windowMs, out kind);
        return kind;
    }

    /// <summary>与 <see cref="Find"/> 相同，但用返回值区分「命中 Unknown 设备」与「窗口内没有记录」。</summary>
    public bool TryFind(int vk, int scanCode, bool isUp, uint now, uint windowMs,
        out LockPolicy.RawKeyboardKind kind)
    {
        int scan = scanCode & 0xFF;
        uint bestSequence = 0;
        LockPolicy.RawKeyboardKind bestKind = LockPolicy.RawKeyboardKind.Unknown;

        for (int i = 0; i < Capacity; i++)
        {
            int index = head - 1 - i;
            if (index < 0)
                index += Capacity;

            Slot slot = slots[index];
            if (slot.Sequence == 0 || slot.IsUp != isUp)
                continue;

            // 有符号差值：允许 Raw Input 与钩子时间戳有 ±window 的微小正负偏移，
            // 同时天然免疫 49.7 天回绕（uint 差值转 int 后仍落在 [-window, window]）。
            int window = (int)windowMs;
            int diff = unchecked((int)(now - slot.TimestampMs));
            if (diff < -window || diff > window)
                continue;

            bool scanMatches = scan == 0 || slot.MakeCode == scan;
            bool vkMatches = vk == 0xE5 || slot.VKey == vk;
            if (!scanMatches)
                continue;
            if (!vkMatches)
                continue;

            if (slot.Sequence > bestSequence)
            {
                bestSequence = slot.Sequence;
                bestKind = slot.Kind;
            }
        }

        kind = bestKind;
        return bestSequence != 0;
    }
}
