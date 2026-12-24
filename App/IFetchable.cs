namespace HwMonitor;

/// <summary>
/// Audit item #2 (UI-thread I/O): cards that must query the OS/hardware once per sensor
/// tick implement this so MainForm can run the work in two phases. Fetch() executes on
/// the polling (background) thread and must only acquire data into private fields — it
/// never touches a control. ApplyFetch() executes on the UI thread and only paints
/// values that Fetch() already gathered. This keeps SMART ioctls, network adapter
/// enumeration and DriveInfo volume queries off the message loop, so slow USB drives,
/// flaky NIC drivers or a VPN churn storm can never stall the UI.
/// </summary>
internal interface IFetchable
{
    /// <summary>Background phase: pure data acquisition, no control mutation.</summary>
    void Fetch();

    /// <summary>UI phase: paint pre-fetched values only. <paramref name="samples"/> is how many
    /// one-second graph samples the reading stands for; 0 repaints without recording.</summary>
    void ApplyFetch(int samples = 0);

    /// <summary>True when the card must keep fetching while hidden, to keep its graph going.</summary>
    bool HasHistory => false;
}