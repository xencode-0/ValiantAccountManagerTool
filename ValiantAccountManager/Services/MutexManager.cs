namespace ValiantAccountManager.Services;

/// <summary>
/// The Roblox client refuses to start if the named mutex "ROBLOX_singletonMutex" already exists.
/// We create and hold it first, for the whole lifetime of this app.
/// </summary>
public static class MutexManager
{
    private static Mutex? _mutex;

    public static bool Held { get; private set; }

    public static bool Acquire()
    {
        _mutex = new Mutex(true, "ROBLOX_singletonMutex", out var createdNew);
        Held = createdNew;
        return createdNew;
    }

    public static void Release()
    {
        if (_mutex == null) return;
        try { if (Held) _mutex.ReleaseMutex(); } catch { }
        _mutex.Dispose();
        _mutex = null;
        Held = false;
    }
}
