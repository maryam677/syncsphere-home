using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using WinFormsApp2.classes;
using WinFormsApp2.SmartHomeSecurity;

namespace Smarthome_.net9
{
    public partial class dashboard
    {
        private void LoadSecurityStatus()
        {
            _ = LoadSecurityStatusAsync(silentOnError: false, CancellationToken.None);
        }

        private async Task LoadSecurityStatusAsync(
            bool silentOnError,
            CancellationToken cancellationToken,
            bool propagateErrors = false)
        {
            if (!UserSession.IsLoggedIn || IsDisposed || Disposing)
            {
                SafeDashboardBeginInvoke(ResetSecurityStatus);
                return;
            }

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                int userId = UserSession.UserID;

                var security = await new SqlSecurityRepository()
                    .LoadForUserAsync(userId, includeDetails: false, cancellationToken)
                    .ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();

                if (IsDisposed || Disposing || userId != UserSession.UserID)
                    return;

                SafeDashboardInvoke(() =>
                {
                    if (userId != UserSession.UserID)
                        return;
                    var available = security.Devices.Where(d => d.ZoneId.HasValue && d.Available &&
                        d.Capability is "Motion" or "Door").ToArray();
                    bool armed = security.Alarm.State != AlarmState.Disarmed;
                    bool alarm = security.Alarm.State == AlarmState.Triggered;
                    bool degraded = security.Zones.Any(z => !available.Any(d => d.ZoneId == z.Id)) ||
                        security.Devices.Any(d => d.Capability is "Door" or "Motion" && (!d.ZoneId.HasValue || !d.Available));
                    string coverage = alarm ? "Simulated alarm active" :
                        security.Devices.Count == 0 ? "No security devices" :
                        security.Zones.Count == 0 ? "No zones configured" :
                        !armed ? "Disarmed · Not monitoring" : available.Length == 0 ? "No available sensors" :
                        degraded ? "Monitoring · Limited coverage" : "Monitoring (simulated)";
                    SetLabel(lblsecure, coverage, alarm ? Color.OrangeRed : armed && !degraded ? Color.LimeGreen : Color.Orange);

                    int active = security.Cameras.Count(camera => camera.IsOn && camera.IsOnline);
                    SetLabel(lblactive, security.Cameras.Count == 0 ? "No cameras" :
                        $"{active} active · {security.Cameras.Count(camera => !camera.IsOnline)} offline",
                        active > 0 ? Color.LimeGreen : Color.Silver);
                    SetLabel(lblarmed, alarm ? security.Alarm.Acknowledged ? "Alarm acknowledged" : "Alarm active" :
                        !armed && security.Zones.Count == 0 ? "Unconfigured" : security.Alarm.State.ToString(),
                        alarm ? Color.OrangeRed : armed ? Color.LimeGreen : Color.Orange);

                    var latestDoor = security.Zones.Where(zone => zone.DoorTime.HasValue)
                        .OrderByDescending(zone => zone.DoorTime).FirstOrDefault();
                    var locks = security.Devices.Where(d => d.Capability == "Lock").ToArray();
                    int locked = locks.Count(d => d.Available && d.Observation == "Locked");
                    int unlocked = locks.Count(d => d.Available && d.Observation == "Unlocked");
                    string door = latestDoor is null ? "No door data" : $"{latestDoor.Door} (simulated)";
                    if (locks.Length > 0)
                        door += $" · {locked} locked, {unlocked} unlocked, {locks.Length-locked-unlocked} unavailable/unknown";
                    SetLabel(lbllocked, door, latestDoor?.Door == "Open" || unlocked > 0 ? Color.OrangeRed : Color.Silver);

                    var motion = security.Zones.Where(zone => zone.MotionTime.HasValue)
                        .OrderByDescending(zone => zone.MotionTime).FirstOrDefault();
                    if (motion?.MotionTime is { } time)
                    {
                        var now = DateTime.Now;
                        bool recent = time >= now.AddMinutes(-5) && time <= now;
                        SetLabel(lblnoactivity,
                            recent ? (motion.MotionSimulated ? "Simulated Motion" : "Recent Motion") : "See Events",
                            recent ? Color.OrangeRed : Color.Silver);
                    }
                    else
                    {
                        SetLabel(lblnoactivity, security.Devices.Any(d => d.Capability == "Motion")
                            ? "No motion observations" : "No motion sensors", Color.Silver);
                    }
                });
            }
            catch (Exception ex) when (DatabaseHelper.IsCancellationException(ex, cancellationToken))
            {
                if (propagateErrors)
                {
                    if (ex is OperationCanceledException)
                        throw;
                    throw new OperationCanceledException("Security sync cancelled.", ex, cancellationToken);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Could not refresh security status. {ex}");

                if (!silentOnError)
                {
                    SafeDashboardBeginInvoke(() =>
                    {
                        ResetSecurityStatus();
                        SetLabel(lblsecure, "Unavailable", Color.OrangeRed);
                    });
                }

                if (propagateErrors)
                    throw;
            }
        }

        private void ResetSecurityStatus()
        {
            SetLabel(lblsecure, "Not monitored", Color.Silver);
            SetLabel(lblactive, "No data", Color.Silver);
            SetLabel(lbllocked, "No data", Color.Silver);
            SetLabel(lblnoactivity, "No data", Color.Silver);
            SetLabel(lblarmed, "No data", Color.Silver);
        }
    }
}
