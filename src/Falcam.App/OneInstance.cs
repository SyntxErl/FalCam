namespace Falcam.App;

/// <summary>
/// Lets one FalCam run at a time. Two would each keep the library in memory, and the one closed last would
/// overwrite what the other saved.
/// </summary>
internal sealed class OneInstance : IDisposable
{
    private readonly EventWaitHandle _call;
    private readonly ManualResetEvent _closed = new(false);
    private readonly Thread? _waiting;

    /// <param name="name">Shared by every FalCam of this user.</param>
    /// <param name="wanted">Called, on another thread, when another FalCam was started.</param>
    internal OneInstance(string name, Action wanted)
    {
        _call = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}", out bool isNew);
        IsFirst = isNew;
        if (!isNew) { _call.Set(); return; }
        // A thread of its own, because one can wait for its end. The thread pool lets go of the name some time later.
        _waiting = new Thread(() => { while (WaitHandle.WaitAny([_call, _closed]) == 0) wanted(); }) { IsBackground = true, Name = "Other FalCam" };
        _waiting.Start();
    }

    /// <summary>Whether no other FalCam was running.</summary>
    internal bool IsFirst { get; }

    public void Dispose()
    {
        _closed.Set();
        // The time limit is for a call that is just being answered.
        if (_waiting?.Join(1000) == false) return;
        _call.Dispose();
        _closed.Dispose();
    }
}
