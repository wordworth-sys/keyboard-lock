/// <summary>
/// VK_F24 闭环心跳的纯逻辑看门狗：发送探针后 300ms 内必须收到回执，否则判定钩子被系统静默摘除。
/// 与 Win32 完全解耦，可在测试里用任意时间戳（含 49.7 天回绕）高密度验证。
///
/// 时间全部使用 <see cref="System.Environment.TickCount"/> 语义的 int 毫秒值；
/// 所有差值都用 unchecked 减法，回绕时结果仍然正确。
/// 迟到的回执（上一次探针、或发送前的旧回执）不会为当前探针洗白：只认「在途期间」到达的回执。
/// </summary>
internal sealed class ProbeWatchdog
{
    public const int AckTimeoutMs = 300;

    private int lastSent;
    private bool pending;
    private int sentCount;
    private int ackCount;
    private int faultCount;

    /// <summary>探针发出次数。</summary>
    public int SentCount
    {
        get { return sentCount; }
    }

    /// <summary>回执次数。</summary>
    public int AckCount
    {
        get { return ackCount; }
    }

    /// <summary>判定为钩子失联的次数（每次失联只计一次，直到重新发探针）。</summary>
    public int FaultCount
    {
        get { return faultCount; }
    }

    /// <summary>是否有尚未超时/未回执的探针在途。</summary>
    public bool IsPending
    {
        get { return pending; }
    }

    /// <summary>记录一次探针发送；在途探针未结算时重复调用会被忽略，避免覆盖发送时间戳。</summary>
    public bool OnProbeSent(int now)
    {
        if (pending)
            return false;

        lastSent = now;
        pending = true;
        sentCount++;
        return true;
    }

    /// <summary>探针根本没有注入成功（SendInput 返回 0，例如被 UIPI 拦截）：取消在途状态，不计失联。</summary>
    public void CancelPending()
    {
        pending = false;
    }

    /// <summary>收到闭环回执。只有正在等待的回执才能结算在途探针；迟到回执只计数。</summary>
    public void OnProbeAck()
    {
        ackCount++;
        if (pending)
            pending = false;
    }

    /// <summary>
    /// 到达检查点：若在途探针已满 300ms 仍未回执，返回 true 并结算为一次失联。
    /// </summary>
    public bool Evaluate(int now)
    {
        if (!pending)
            return false;

        if (unchecked(now - lastSent) < AckTimeoutMs)
            return false;

        pending = false;
        faultCount++;
        return true;
    }
}
