using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace PrimeDesktop.Models;

public enum DeviceConnectionState
{
    Disconnected,
    Connecting,
    Connected
}

public class AvatarSegment : INotifyPropertyChanged
{
    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive != value)
            {
                _isActive = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public class ChatItem : INotifyPropertyChanged
{
    private string _displayName = string.Empty;
    private string _username = string.Empty;
    private string _lastMessage = string.Empty;
    private string _lastMessageTime = string.Empty;
    private int _unreadCount;
    private bool _isOnline;
    private bool _isTyping;
    private string _activityState = "IDLE";
    private string? _avatarPath;
    private DeviceConnectionState _connectionState = DeviceConnectionState.Disconnected;
    private string _peerId = string.Empty;
    private string _deviceAddress = string.Empty;
    private bool _isMuted;
    private bool _isPinned;
    private long _pinnedTimestamp;
    private bool _isArchived;
    private string? _pinnedMessageId;
    private string? _pinnedMessageText;
    private string? _pinnedMessageSender;
    private string? _coverPath;
    private string _bio = string.Empty;
    private string _avatarFrame = "default";
    private int _currentAvatarIndex;
    private ObservableCollection<string> _avatarHistory = new();
    private string _clientPlatform = "unknown";
    private int _remoteVersion = 1;

    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// Opaque, anonymized peer identifier. Hardware MAC addresses are never stored here.
    /// </summary>
    public string PeerId
    {
        get => _peerId;
        set => SetField(ref _peerId, value);
    }

    /// <summary>
    /// Hardware device address or network IP used for physical connection.
    /// </summary>
    public string DeviceAddress
    {
        get => !string.IsNullOrEmpty(_deviceAddress) ? _deviceAddress : _peerId;
        set => SetField(ref _deviceAddress, value);
    }

    public bool IsBluetoothDevice { get; set; } = true;

    public bool IsNotesChat =>
        string.Equals(Id, "local_notes", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(PeerId, "peer_prime_notes", StringComparison.OrdinalIgnoreCase);

    public bool IsNotNotesChat => !IsNotesChat;

    public string? AvatarPath
    {
        get => _avatarPath;
        set
        {
            if (SetField(ref _avatarPath, value))
            {
                if (!string.IsNullOrEmpty(value) && File.Exists(value))
                {
                    AddAvatarToHistory(value);
                }
                OnPropertyChanged(nameof(HasAvatar));
                OnPropertyChanged(nameof(CurrentAvatarDisplayPath));
                OnPropertyChanged(nameof(AvatarCounterText));
                OnPropertyChanged(nameof(HasMultipleAvatars));
                OnPropertyChanged(nameof(CanGoPreviousAvatar));
                OnPropertyChanged(nameof(CanGoNextAvatar));
            }
        }
    }

    [JsonIgnore]
    public ObservableCollection<AvatarSegment> AvatarSegments { get; } = new();

    public void UpdateAvatarSegments()
    {
        int count = _avatarHistory?.Count ?? 0;
        if (count <= 1)
        {
            AvatarSegments.Clear();
            return;
        }

        while (AvatarSegments.Count < count)
        {
            AvatarSegments.Add(new AvatarSegment());
        }
        while (AvatarSegments.Count > count)
        {
            AvatarSegments.RemoveAt(AvatarSegments.Count - 1);
        }

        for (int i = 0; i < count; i++)
        {
            AvatarSegments[i].IsActive = (i == _currentAvatarIndex);
        }
    }

    public ObservableCollection<string> AvatarHistory
    {
        get => _avatarHistory;
        set
        {
            if (SetField(ref _avatarHistory, value))
            {
                OnPropertyChanged(nameof(CurrentAvatarDisplayPath));
                OnPropertyChanged(nameof(AvatarCounterText));
                OnPropertyChanged(nameof(HasMultipleAvatars));
                OnPropertyChanged(nameof(CanGoPreviousAvatar));
                OnPropertyChanged(nameof(CanGoNextAvatar));
                OnPropertyChanged(nameof(HasAvatar));
                UpdateAvatarSegments();
            }
        }
    }

    public int CurrentAvatarIndex
    {
        get => _currentAvatarIndex;
        set
        {
            if (SetField(ref _currentAvatarIndex, value))
            {
                OnPropertyChanged(nameof(CurrentAvatarDisplayPath));
                OnPropertyChanged(nameof(AvatarCounterText));
                OnPropertyChanged(nameof(CanGoPreviousAvatar));
                OnPropertyChanged(nameof(CanGoNextAvatar));
                UpdateAvatarSegments();
            }
        }
    }

    [JsonIgnore]
    public string? CurrentAvatarDisplayPath
    {
        get
        {
            if (_avatarHistory != null && _avatarHistory.Count > 0 && _currentAvatarIndex >= 0 && _currentAvatarIndex < _avatarHistory.Count)
            {
                return _avatarHistory[_currentAvatarIndex];
            }
            return _avatarPath;
        }
    }

    [JsonIgnore]
    public string AvatarCounterText
    {
        get
        {
            int count = _avatarHistory?.Count ?? 0;
            if (count == 0) return HasAvatar ? "1/1" : "0/0";
            return $"{_currentAvatarIndex + 1}/{count}";
        }
    }

    [JsonIgnore]
    public bool HasMultipleAvatars => (_avatarHistory?.Count ?? 0) > 1;

    [JsonIgnore]
    public bool CanGoPreviousAvatar => HasMultipleAvatars;

    [JsonIgnore]
    public bool CanGoNextAvatar => HasMultipleAvatars;

    [JsonIgnore]
    public bool HasAvatar => (!string.IsNullOrEmpty(CurrentAvatarDisplayPath) && File.Exists(CurrentAvatarDisplayPath)) ||
                             (!string.IsNullOrEmpty(_avatarPath) && File.Exists(_avatarPath));

    public void AddAvatarToHistory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

        string? newHash = PrimeDesktop.Services.AvatarManager.ComputeFileSha256(path);
        if (!string.IsNullOrEmpty(newHash))
        {
            // Remove any existing entries with identical content hash
            for (int i = _avatarHistory.Count - 1; i >= 0; i--)
            {
                string existing = _avatarHistory[i];
                if (existing == path || PrimeDesktop.Services.AvatarManager.ComputeFileSha256(existing) == newHash)
                {
                    _avatarHistory.RemoveAt(i);
                }
            }
        }
        else
        {
            _avatarHistory.Remove(path);
        }

        _avatarHistory.Insert(0, path);
        _avatarPath = path;
        _currentAvatarIndex = 0;
        OnPropertyChanged(nameof(AvatarPath));
        OnPropertyChanged(nameof(CurrentAvatarDisplayPath));
        OnPropertyChanged(nameof(AvatarCounterText));
        OnPropertyChanged(nameof(HasMultipleAvatars));
        OnPropertyChanged(nameof(CanGoPreviousAvatar));
        OnPropertyChanged(nameof(CanGoNextAvatar));
        OnPropertyChanged(nameof(HasAvatar));
        UpdateAvatarSegments();
    }

    public void DeduplicateAvatarHistory()
    {
        if (_avatarHistory == null || _avatarHistory.Count == 0) return;

        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = _avatarHistory.Count - 1; i >= 0; i--)
        {
            string p = _avatarHistory[i];
            if (string.IsNullOrWhiteSpace(p) || !File.Exists(p))
            {
                _avatarHistory.RemoveAt(i);
                continue;
            }

            string? hash = PrimeDesktop.Services.AvatarManager.ComputeFileSha256(p);
            if (!string.IsNullOrEmpty(hash))
            {
                if (seenHashes.Contains(hash))
                {
                    _avatarHistory.RemoveAt(i);
                }
                else
                {
                    seenHashes.Add(hash);
                }
            }
        }

        if (_currentAvatarIndex >= _avatarHistory.Count)
        {
            _currentAvatarIndex = Math.Max(0, _avatarHistory.Count - 1);
        }
        _avatarPath = _avatarHistory.Count > 0 ? _avatarHistory[_currentAvatarIndex] : null;
        OnPropertyChanged(nameof(AvatarPath));
        OnPropertyChanged(nameof(CurrentAvatarDisplayPath));
        OnPropertyChanged(nameof(AvatarCounterText));
        OnPropertyChanged(nameof(HasMultipleAvatars));
        OnPropertyChanged(nameof(CanGoPreviousAvatar));
        OnPropertyChanged(nameof(CanGoNextAvatar));
        OnPropertyChanged(nameof(HasAvatar));
        UpdateAvatarSegments();
    }

    public void NextAvatar()
    {
        if (_avatarHistory != null && _avatarHistory.Count > 1)
        {
            CurrentAvatarIndex = (CurrentAvatarIndex + 1) % _avatarHistory.Count;
        }
    }

    public void PrevAvatar()
    {
        if (_avatarHistory != null && _avatarHistory.Count > 1)
        {
            CurrentAvatarIndex = (CurrentAvatarIndex - 1 + _avatarHistory.Count) % _avatarHistory.Count;
        }
    }

    public void RemoveCurrentAvatar()
    {
        if (_avatarHistory != null && _avatarHistory.Count > 0 && _currentAvatarIndex >= 0 && _currentAvatarIndex < _avatarHistory.Count)
        {
            string toDelete = _avatarHistory[_currentAvatarIndex];
            _avatarHistory.RemoveAt(_currentAvatarIndex);
            try { File.Delete(toDelete); } catch { }

            if (_currentAvatarIndex >= _avatarHistory.Count)
            {
                _currentAvatarIndex = Math.Max(0, _avatarHistory.Count - 1);
            }
            _avatarPath = _avatarHistory.Count > 0 ? _avatarHistory[_currentAvatarIndex] : null;
            OnPropertyChanged(nameof(AvatarPath));
            OnPropertyChanged(nameof(CurrentAvatarDisplayPath));
            OnPropertyChanged(nameof(AvatarCounterText));
            OnPropertyChanged(nameof(HasMultipleAvatars));
            OnPropertyChanged(nameof(CanGoPreviousAvatar));
            OnPropertyChanged(nameof(CanGoNextAvatar));
            OnPropertyChanged(nameof(HasAvatar));
            UpdateAvatarSegments();
        }
    }

    public ObservableCollection<ChatMessage> Messages { get; } = new();

    public ChatItem()
    {
        Messages.CollectionChanged += (s, e) => UpdateMessageSpacers();
    }

    public void UpdateMessageSpacers()
    {
        if (Messages == null || Messages.Count == 0) return;
        for (int i = 0; i < Messages.Count; i++)
        {
            var msg = Messages[i];
            bool isFirst = (i == 0);
            bool isLast = (i == Messages.Count - 1);
            if (msg.IsFirstMessageInChat != isFirst) msg.IsFirstMessageInChat = isFirst;
            if (msg.IsLastMessageInChat != isLast) msg.IsLastMessageInChat = isLast;

            bool groupedPrev = false;
            if (i > 0 && !msg.ShowDateHeader)
            {
                var prev = Messages[i - 1];
                groupedPrev = prev.IsFromMe == msg.IsFromMe &&
                              Math.Abs(msg.Timestamp - prev.Timestamp) <= 180_000;
            }
            bool groupedNext = false;
            if (i < Messages.Count - 1)
            {
                var next = Messages[i + 1];
                groupedNext = !next.ShowDateHeader &&
                              next.IsFromMe == msg.IsFromMe &&
                              Math.Abs(next.Timestamp - msg.Timestamp) <= 180_000;
            }
            msg.IsGroupedWithPrevious = groupedPrev;
            msg.IsGroupedWithNext = groupedNext;
        }
    }

    public string DisplayName
    {
        get => _displayName;
        set
        {
            if (SetField(ref _displayName, value))
            {
                OnPropertyChanged(nameof(Initials));
            }
        }
    }

    public string Username
    {
        get => _username;
        set => SetField(ref _username, value);
    }

    public string LastMessage
    {
        get => _lastMessage;
        set
        {
            if (SetField(ref _lastMessage, value))
            {
                OnPropertyChanged(nameof(DisplaySubtitle));
            }
        }
    }

    public string LastMessageTime
    {
        get => _lastMessageTime;
        set => SetField(ref _lastMessageTime, value);
    }

    public int UnreadCount
    {
        get => _unreadCount;
        set => SetField(ref _unreadCount, value);
    }

    public bool IsOnline
    {
        get => _isOnline;
        set
        {
            if (SetField(ref _isOnline, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusColorHex));
                OnPropertyChanged(nameof(IsOnlineIndicatorVisible));
                OnPropertyChanged(nameof(IsActiveState));
                OnPropertyChanged(nameof(DisplaySubtitle));
                OnPropertyChanged(nameof(DisplaySubtitleColorHex));
            }
        }
    }

    public bool IsTyping
    {
        get => _isTyping;
        set
        {
            if (SetField(ref _isTyping, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusColorHex));
                OnPropertyChanged(nameof(IsActiveState));
                OnPropertyChanged(nameof(DisplaySubtitle));
                OnPropertyChanged(nameof(DisplaySubtitleColorHex));
            }
        }
    }

    public string ActivityState
    {
        get => _activityState;
        set
        {
            if (SetField(ref _activityState, value ?? "IDLE"))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusColorHex));
                OnPropertyChanged(nameof(IsActiveState));
                OnPropertyChanged(nameof(DisplaySubtitle));
                OnPropertyChanged(nameof(DisplaySubtitleColorHex));
            }
        }
    }

    public DeviceConnectionState ConnectionState
    {
        get => _connectionState;
        set
        {
            if (SetField(ref _connectionState, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusColorHex));
                OnPropertyChanged(nameof(IsOnlineIndicatorVisible));
                OnPropertyChanged(nameof(IsActiveState));
                OnPropertyChanged(nameof(DisplaySubtitle));
                OnPropertyChanged(nameof(DisplaySubtitleColorHex));
            }
        }
    }

    [JsonIgnore]
    public bool IsActiveState => (!string.IsNullOrEmpty(ActivityState) && !ActivityState.Equals("IDLE", StringComparison.OrdinalIgnoreCase)) || IsTyping;

    [JsonIgnore]
    public string DisplaySubtitle => IsActiveState ? StatusText : LastMessage;

    [JsonIgnore]
    public string DisplaySubtitleColorHex => IsActiveState ? StatusColorHex : "#8B949E";

    [JsonIgnore]
    public string StatusText
    {
        get
        {
            if (IsNotesChat) return string.Empty;
            if (!string.IsNullOrEmpty(ActivityState) && !ActivityState.Equals("IDLE", StringComparison.OrdinalIgnoreCase))
            {
                var upper = ActivityState.ToUpperInvariant();
                if (upper == "TYPING") return "Печатает...";
                if (upper == "RECORDING_VOICE" || upper == "RECORDING_AUDIO") return "Записывает ГС...";
                if (upper == "SENDING_VOICE" || upper == "SENDING_AUDIO") return "Отправляет ГС...";
                if (upper == "RECORDING_VIDEO_NOTE") return "Записывает кружок...";
                if (upper == "SENDING_VIDEO_NOTE") return "Отправляет кружок...";
                if (upper == "SELECTING_MEDIA") return "Выбирает медиа...";
                if (upper == "SELECTING_FILE") return "Выбирает файл...";
                if (upper == "SENDING_PHOTO" || upper == "SENDING_VIDEO" || upper == "SENDING_MEDIA") return "Отправляет медиа...";
                if (upper == "SENDING_FILE") return "Отправляет файл...";
                if (upper == "VIEWING_PHOTO") return "Смотрит фото";
                if (upper == "VIEWING_VIDEO") return "Смотрит видео";
                if (upper == "VIEWING_FILE") return "Смотрит файл";
                if (upper == "LISTENING_MUSIC" || upper == "LISTENING_AUDIO" || upper.StartsWith("LISTENING_TRACK")) return "Слушает аудио...";
                if (upper == "READING_MODE") return "В режиме чтения";
                return "Активность...";
            }
            if (IsTyping) return "Печатает...";
            if (IsOnline || ConnectionState == DeviceConnectionState.Connected)
                return "в сети";
            if (ConnectionState == DeviceConnectionState.Connecting)
                return "Установка связи...";
            return "не в сети";
        }
    }

    [JsonIgnore]
    public string StatusColorHex
    {
        get
        {
            if (!string.IsNullOrEmpty(ActivityState) && !ActivityState.Equals("IDLE", StringComparison.OrdinalIgnoreCase))
            {
                var upper = ActivityState.ToUpperInvariant();
                if (upper == "SENDING_VIDEO_NOTE" || upper.StartsWith("RECORDING")) return "#4D9FFF"; // Accent brand blue
                if (upper.StartsWith("SENDING") || upper.StartsWith("SELECTING")) return "#2EA043"; // Success green
                if (upper.StartsWith("VIEWING")) return "#A371F7"; // Purple
                if (upper.StartsWith("LISTENING")) return "#E36209"; // Orange
                if (upper == "READING_MODE") return "#58A6FF";
                return "#2EA043";
            }
            if (IsTyping) return "#2EA043";
            return ConnectionState switch
            {
                DeviceConnectionState.Connected => "#2EA043", // Green
                DeviceConnectionState.Connecting => "#D29922", // Amber
                _ => "#8B949E" // Muted gray
            };
        }
    }

    [JsonIgnore]
    public bool IsOnlineIndicatorVisible => !IsNotesChat && ConnectionState == DeviceConnectionState.Connected;

    public bool IsMuted
    {
        get => _isMuted;
        set => SetField(ref _isMuted, value);
    }

    [JsonIgnore]
    public string Initials
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DisplayName)) return "?";
            var parts = DisplayName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return $"{char.ToUpper(parts[0][0])}{char.ToUpper(parts[1][0])}";
            return char.ToUpper(parts[0][0]).ToString();
        }
    }

    public string ClientPlatform
    {
        get => _clientPlatform;
        set
        {
            if (SetField(ref _clientPlatform, value ?? "unknown"))
            {
                OnPropertyChanged(nameof(IsDesktopPlatform));
                OnPropertyChanged(nameof(IsMobilePlatform));
                OnPropertyChanged(nameof(HasPlatformBadge));
                OnPropertyChanged(nameof(PlatformDisplayName));
                OnPropertyChanged(nameof(PlatformBadgeKind));
            }
        }
    }

    public int RemoteVersion
    {
        get => _remoteVersion;
        set => SetField(ref _remoteVersion, value);
    }

    public bool IsPinned
    {
        get => _isPinned;
        set => SetField(ref _isPinned, value);
    }

    public long PinnedTimestamp
    {
        get => _pinnedTimestamp;
        set => SetField(ref _pinnedTimestamp, value);
    }

    public bool IsArchived
    {
        get => _isArchived;
        set => SetField(ref _isArchived, value);
    }

    public string? PinnedMessageId
    {
        get => _pinnedMessageId;
        set
        {
            if (SetField(ref _pinnedMessageId, value))
            {
                OnPropertyChanged(nameof(HasPinnedMessage));
            }
        }
    }

    public string? PinnedMessageText
    {
        get => _pinnedMessageText;
        set => SetField(ref _pinnedMessageText, value);
    }

    public string? PinnedMessageSender
    {
        get => _pinnedMessageSender;
        set => SetField(ref _pinnedMessageSender, value);
    }

    public string? CoverPath
    {
        get => _coverPath;
        set
        {
            if (SetField(ref _coverPath, value))
            {
                OnPropertyChanged(nameof(HasCover));
            }
        }
    }

    [JsonIgnore]
    public bool HasCover => !string.IsNullOrEmpty(_coverPath) && File.Exists(_coverPath);

    public string Bio
    {
        get => _bio;
        set
        {
            if (SetField(ref _bio, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasBio));
            }
        }
    }

    [JsonIgnore]
    public bool HasBio => !string.IsNullOrWhiteSpace(_bio);

    public string AvatarFrame
    {
        get => _avatarFrame;
        set => SetField(ref _avatarFrame, string.IsNullOrWhiteSpace(value) ? "default" : value);
    }

    [JsonIgnore]
    public bool HasPinnedMessage => !string.IsNullOrWhiteSpace(_pinnedMessageId);

    [JsonIgnore]
    public bool IsDesktopPlatform => _clientPlatform.Equals("desktop", StringComparison.OrdinalIgnoreCase) || _clientPlatform.Equals("pc", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsMobilePlatform => _clientPlatform.Equals("android", StringComparison.OrdinalIgnoreCase) || _clientPlatform.Equals("mobile", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool HasPlatformBadge => !IsNotesChat && (IsDesktopPlatform || IsMobilePlatform);

    [JsonIgnore]
    public string PlatformDisplayName => IsDesktopPlatform ? "Prime Desktop (ПК)" : (IsMobilePlatform ? "Prime Messenger (Android)" : "Prime Client");

    [JsonIgnore]
    public MahApps.Metro.IconPacks.PackIconLucideKind PlatformBadgeKind => IsDesktopPlatform ? MahApps.Metro.IconPacks.PackIconLucideKind.Laptop : MahApps.Metro.IconPacks.PackIconLucideKind.Smartphone;

    public ChatItem CloneSnapshot()
    {
        var clone = new ChatItem
        {
            Id = this.Id,
            PeerId = this.PeerId,
            DeviceAddress = this.DeviceAddress,
            DisplayName = this.DisplayName,
            Username = this.Username,
            LastMessage = this.LastMessage,
            LastMessageTime = this.LastMessageTime,
            UnreadCount = this.UnreadCount,
            IsOnline = this.IsOnline,
            IsBluetoothDevice = this.IsBluetoothDevice,
            IsMuted = this.IsMuted,
            IsPinned = this.IsPinned,
            PinnedTimestamp = this.PinnedTimestamp,
            IsArchived = this.IsArchived,
            PinnedMessageId = this.PinnedMessageId,
            PinnedMessageText = this.PinnedMessageText,
            PinnedMessageSender = this.PinnedMessageSender,
            AvatarPath = this.AvatarPath,
            ClientPlatform = this.ClientPlatform,
            RemoteVersion = this.RemoteVersion
        };

        if (this.AvatarHistory != null && this.AvatarHistory.Count > 0)
        {
            clone.AvatarHistory = new ObservableCollection<string>(this.AvatarHistory);
        }

        if (this.Messages != null)
        {
            foreach (var msg in this.Messages.ToList())
            {
                clone.Messages.Add(msg.CloneSnapshot());
            }
        }

        return clone;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        if (propertyName == nameof(DisplayName)) OnPropertyChanged(nameof(Initials));
        return true;
    }
}
