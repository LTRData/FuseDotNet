using System;

namespace FuseDotNet;

/// <summary>Indicates that libfuse failed during setup, mounting or request processing.</summary>
public sealed class FuseMountException : Exception
{
    /// <summary>The exact result returned by libfuse, including unrecognized values.</summary>
    public FuseMainResult Result { get; }

    /// <summary>Creates an exception for a libfuse exit status.</summary>
    public FuseMountException(FuseMainResult result)
        : base(GetMessage(result))
    {
        Result = result;
    }

    private static string GetMessage(FuseMainResult result)
    {
        var reason = result switch
        {
            FuseMainResult.InvalidArguments => "Invalid command-line arguments",
            FuseMainResult.NoMountPoint => "No mount point specified",
            FuseMainResult.SetupFailed => "FUSE setup failed",
            FuseMainResult.MountFailed => "Mounting failed",
            FuseMainResult.DaemonizeFailed => "Failed to detach from the session",
            FuseMainResult.SignalHandlersFailed => "Failed to install signal handlers",
            FuseMainResult.RuntimeError => "Failed to initialize or run the request loop",
            FuseMainResult.LoopError => "The request loop failed",
            _ => "Unknown failure"
        };

        return $"libfuse exited with code {(int)result}: {reason}. Check standard error for details.";
    }
}