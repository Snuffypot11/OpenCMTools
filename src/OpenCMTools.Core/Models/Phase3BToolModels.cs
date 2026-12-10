using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace OpenCMTools.Core.Models
{
    public sealed class RemoteLogFileInfo : INotifyPropertyChanged
    {
        private long _sizeBytes;
        private DateTime _lastWriteTime;
        private bool _isSelected;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string FileName { get; set; } = string.Empty;
        public string FullUncPath { get; set; } = string.Empty;
        public string FolderLabel { get; set; } = string.Empty;

        public long SizeBytes
        {
            get => _sizeBytes;
            set
            {
                if (_sizeBytes == value) return;
                _sizeBytes = value;
                OnPropertyChanged(nameof(SizeBytes));
                OnPropertyChanged(nameof(SizeDisplay));
            }
        }

        public DateTime LastWriteTime
        {
            get => _lastWriteTime;
            set
            {
                if (_lastWriteTime == value) return;
                _lastWriteTime = value;
                OnPropertyChanged(nameof(LastWriteTime));
            }
        }

        public string Category { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged(nameof(IsSelected));
            }
        }

        public string SizeDisplay => SizeBytes >= 1024 * 1024
            ? $"{SizeBytes / (1024.0 * 1024.0):0.0} MB"
            : SizeBytes >= 1024
                ? $"{SizeBytes / 1024.0:0.0} KB"
                : $"{SizeBytes} B";

        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public enum CmTraceSeverity
    {
        Info = 1,
        Warning = 2,
        Error = 3
    }

    public sealed class CmTraceLogEntry
    {
        public DateTime? Timestamp { get; set; }
        public string TimestampDisplay => Timestamp.HasValue ? Timestamp.Value.ToString("yyyy-MM-dd HH:mm:ss.fff") : string.Empty;
        public string SourceFile { get; set; } = string.Empty;
        public string Component { get; set; } = string.Empty;
        public string Thread { get; set; } = string.Empty;
        public string Context { get; set; } = string.Empty;
        public string FileReference { get; set; } = string.Empty;
        public CmTraceSeverity Severity { get; set; } = CmTraceSeverity.Info;
        public string SeverityLabel => Severity switch
        {
            CmTraceSeverity.Error => "Error",
            CmTraceSeverity.Warning => "Warning",
            _ => "Info"
        };
        public string Message { get; set; } = string.Empty;
    }

    public sealed class RemoteUserSessionInfo
    {
        public string DeviceName { get; set; } = string.Empty;
        public int SessionId { get; set; }
        public string Domain { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string FullUserName => string.IsNullOrWhiteSpace(Domain) ? UserName : $"{Domain}\\{UserName}";
        public string SessionName { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string ClientName { get; set; } = string.Empty;
        public DateTime? LogonTime { get; set; }
        public DateTime? ConnectTime { get; set; }
        public TimeSpan? IdleTime { get; set; }
        public string IdleTimeDisplay
        {
            get
            {
                if (!IdleTime.HasValue) return string.Empty;
                var ts = IdleTime.Value;
                if (ts.TotalSeconds < 60) return "< 1m";
                if (ts.TotalHours < 1) return $"{(int)ts.TotalMinutes}m";
                if (ts.TotalDays < 1) return $"{(int)ts.TotalHours}h {ts.Minutes}m";
                return $"{(int)ts.TotalDays}d {ts.Hours}h";
            }
        }
    }

    public sealed class PendingRebootInspectionRow
    {
        public string DeviceName { get; set; } = string.Empty;
        public bool IsReachable { get; set; } = true;
        public bool IsRebootPending { get; set; }
        public bool CcmClientPending { get; set; }
        public bool CcmHardRebootPending { get; set; }
        public bool CcmInGracePeriod { get; set; }
        public bool CbsRebootPending { get; set; }
        public bool WindowsUpdateRebootRequired { get; set; }
        public bool PendingFileRename { get; set; }
        public int PendingFileRenameCount { get; set; }
        public bool ComputerRenamePending { get; set; }
        public DateTime? LastBootTime { get; set; }
        public double? UptimeHours => LastBootTime.HasValue ? Math.Max(0, (DateTime.Now - LastBootTime.Value).TotalHours) : (double?)null;
        public string UptimeDisplay { get; set; } = string.Empty;
        public string StatusLabel { get; set; } = "Unknown";
        public string ReasonsSummary { get; set; } = string.Empty;
        public string NextMaintenanceWindow { get; set; } = "None";
        public int MaintenanceWindowCount { get; set; }
        public string MaintenanceWindowDetails { get; set; } = string.Empty;
        public string ErrorMessage { get; set; } = string.Empty;

        public string CcmLabel => CcmInGracePeriod ? "Grace Period" : (CcmHardRebootPending ? "Hard Reboot" : (CcmClientPending ? "Yes" : "No"));
        public string CbsLabel => CbsRebootPending ? "Yes" : "No";
        public string WuLabel => WindowsUpdateRebootRequired ? "Yes" : "No";
        public string FileRenameLabel => PendingFileRename ? (PendingFileRenameCount > 0 ? $"Yes ({PendingFileRenameCount})" : "Yes") : "No";
        public string RenameLabel => ComputerRenamePending ? "Yes" : "No";
    }
}
