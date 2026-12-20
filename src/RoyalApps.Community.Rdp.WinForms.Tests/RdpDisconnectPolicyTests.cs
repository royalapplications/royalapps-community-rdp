using System;
using System.Runtime.InteropServices;
using Xunit;

namespace RoyalApps.Community.Rdp.WinForms.Tests;

public class RdpDisconnectPolicyTests
{
    [Fact]
    public void IronRdp_UsesNativeDescriptionForReasonZero()
    {
        var description = RdpControl.GetDisconnectDescription(0, true, reason =>
        {
            Assert.Equal(0, reason);
            return "CredSSP authentication failed.";
        });

        Assert.Equal("CredSSP authentication failed.", description);
    }

    [Fact]
    public void IronRdp_StillReportsDisconnectWhenNativeDescriptionIsUnavailable()
    {
        const string fallback = "No information is available. (Disconnect Reason = 0).";
        Assert.Equal(fallback, RdpControl.GetDisconnectDescription(0, true, _ => " "));
        Assert.Equal(fallback, RdpControl.GetDisconnectDescription(0, true, _ => throw new COMException()));
    }

    [Theory]
    [InlineData(0, "No information is available. (Disconnect Reason = 0).")]
    [InlineData(1, "Local disconnection. (Disconnect Reason = 1).")]
    [InlineData(2, "Remote disconnection by user. (Disconnect Reason = 2).")]
    public void MicrosoftClients_KeepStandardDescriptions(int reason, string expected)
    {
        Assert.Equal(expected, RdpControl.GetDisconnectDescription(reason, false, _ => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData(4360, true, true)]
    [InlineData(4360, false, false)]
    [InlineData(2825, true, false)]
    [InlineData(0, true, false)]
    public void ShouldScheduleSmartReconnectFallback_OnlySchedulesFailedActiveReconnect(
        int disconnectReason,
        bool smartReconnectInProgress,
        bool expected)
    {
        Assert.Equal(
            expected,
            RdpControl.ShouldScheduleSmartReconnectFallback(disconnectReason, smartReconnectInProgress));
    }
}
