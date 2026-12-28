namespace FuseDotNet;

/// <summary>Exit status of libfuse's main procedure. These values are independent of POSIX errno.</summary>
public enum FuseMainResult
{
    /// <summary>The main procedure returned normally.</summary>
    Success = 0,
    /// <summary>Command-line parsing failed.</summary>
    InvalidArguments = 1,
    /// <summary>No mount point was specified.</summary>
    NoMountPoint = 2,
    /// <summary>FUSE setup failed.</summary>
    SetupFailed = 3,
    /// <summary>Mounting failed.</summary>
    MountFailed = 4,
    /// <summary>Detaching from the session failed.</summary>
    DaemonizeFailed = 5,
    /// <summary>Installing signal handlers failed.</summary>
    SignalHandlersFailed = 6,
    /// <summary>Request loop setup failed, or the loop failed on older libfuse versions.</summary>
    RuntimeError = 7,
    /// <summary>Request loop failure returned by libfuse 3.12 and later.</summary>
    LoopError = 8
}