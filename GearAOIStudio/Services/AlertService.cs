using System.Media;
using GearAOIStudio.Models;

namespace GearAOIStudio.Services;

public sealed class AlertService
{
    private DateTime _lastBeepTime = DateTime.MinValue;
    public event Action<AlertRecord>? AlertTriggered;

    public void TriggerNgAlert(string source, InspectionResult result, bool enableSound)
    {
        if (result.Status != InspectionStatus.NG) return;

        var record = new AlertRecord
        {
            Timestamp = DateTime.Now,
            Source = source,
            FileName = result.FileName,
            Reasons = string.Join("；", result.FailureReasons)
        };

        AlertTriggered?.Invoke(record);

        if (enableSound && (DateTime.Now - _lastBeepTime).TotalMilliseconds >= 1200)
        {
            _lastBeepTime = DateTime.Now;
            Task.Run(() =>
            {
                try
                {
                    SystemSounds.Hand.Play();
                }
                catch
                {
                    // Ignore audio device errors in headless/muted environments.
                }
            });
        }
    }
}
