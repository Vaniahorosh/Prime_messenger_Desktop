using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;

using System.IO;
using System.Net.NetworkInformation;

using System.Linq;

using System.Threading.Tasks;

using System.Windows;
using System.Windows.Media;

using System.Windows.Input;

using Microsoft.Win32;

using PrimeDesktop.Models;

using PrimeDesktop.Network;

using PrimeDesktop.Services;
using PrimeDesktop.Views;

namespace PrimeDesktop.ViewModels;

public class MainViewModel : ViewModelBase
{
    public static MainViewModel? Instance { get; private set; }

    private readonly StorageService _storageService = new();

    private readonly AudioService _audioService = new();

    private readonly BluetoothRfcommService _bluetoothService = new();
    private readonly CompanionBridgeService _companionService = new();

    private ObservableCollection<ChatItem> _allChats = new();

    private ObservableCollection<ChatItem> _filteredChats = new();

    private ChatItem? _selectedChat;

    private string _searchQuery = string.Empty;
    private bool _isSearchActive;

    private string _inputMessageText = string.Empty;

    private ChatMessage? _replyMessage;

    private bool _isSettingsOpen;

    private bool _isMediaDrawerOpen;

    private bool _isScanning;

    private string _statusMessage = "Ready";

    private bool _isIncomingTransferActive;
    private double _incomingTransferProgress;
    private string _incomingTransferText = string.Empty;

    public bool IsIncomingTransferActive
    {
        get => _isIncomingTransferActive;
        set => SetProperty(ref _isIncomingTransferActive, value);
    }

    public double IncomingTransferProgress
    {
        get => _incomingTransferProgress;
        set => SetProperty(ref _incomingTransferProgress, value);
    }

    public string IncomingTransferText
    {
        get => _incomingTransferText;
        set => SetProperty(ref _incomingTransferText, value);
    }

    private AppSettings _settings = new();

    private readonly Dictionary<string, System.Windows.Threading.DispatcherTimer> _chatActivityTimers = new();
    private string _myCurrentActivityState = "IDLE";
    private DateTime _lastActivitySentTime = DateTime.MinValue;
    private System.Windows.Threading.DispatcherTimer? _myActivityIdleTimer;

    private string _activeChatFilter = "All";
    public string ActiveChatFilter
    {
        get => _activeChatFilter;
        set
        {
            if (SetProperty(ref _activeChatFilter, value))
            {
                OnPropertyChanged(nameof(IsFilterAll));
                OnPropertyChanged(nameof(IsFilterOnline));
                OnPropertyChanged(nameof(IsFilterUnread));
                OnPropertyChanged(nameof(IsFilterArchive));
                ApplySearchFilter();
            }
        }
    }

    public bool IsFilterAll => _activeChatFilter == "All";
    public bool IsFilterOnline => _activeChatFilter == "Online";
    public bool IsFilterUnread => _activeChatFilter == "Unread";
    public bool IsFilterArchive => _activeChatFilter == "Archive";
    public int ArchivedChatsCount => _allChats.Count(c => c.IsArchived);
    public bool HasArchivedChats => ArchivedChatsCount > 0;
    public int TotalUnreadCount => _allChats.Where(c => !c.IsArchived).Sum(c => c.UnreadCount);
    public bool HasTotalUnread => TotalUnreadCount > 0;
    public string WindowTitle => TotalUnreadCount > 0 ? $"Prime Desktop ({TotalUnreadCount})" : "Prime Desktop";

    public event Action<string>? ScrollToMessageRequested;

    private bool _isChatSearchOpen;
    public bool IsChatSearchOpen
    {
        get => _isChatSearchOpen;
        set
        {
            if (SetProperty(ref _isChatSearchOpen, value) && !value)
            {
                ChatSearchQuery = string.Empty;
            }
        }
    }

    private string _chatSearchQuery = string.Empty;
    public string ChatSearchQuery
    {
        get => _chatSearchQuery;
        set
        {
            if (SetProperty(ref _chatSearchQuery, value))
            {
                UpdateChatSearchMatches();
            }
        }
    }

    private List<string> _chatSearchMatchIds = new();
    private int _chatSearchMatchIndex = -1;
    private string _chatSearchStatusText = string.Empty;
    public string ChatSearchStatusText
    {
        get => _chatSearchStatusText;
        set => SetProperty(ref _chatSearchStatusText, value);
    }

    private bool _isForwardDialogOpen;
    public bool IsForwardDialogOpen
    {
        get => _isForwardDialogOpen;
        set => SetProperty(ref _isForwardDialogOpen, value);
    }

    private string _forwardSearchQuery = string.Empty;
    public string ForwardSearchQuery
    {
        get => _forwardSearchQuery;
        set
        {
            if (SetProperty(ref _forwardSearchQuery, value))
            {
                RefreshForwardCandidateChats();
            }
        }
    }

    private ObservableCollection<ChatItem> _forwardCandidateChats = new();
    public ObservableCollection<ChatItem> ForwardCandidateChats
    {
        get => _forwardCandidateChats;
        set => SetProperty(ref _forwardCandidateChats, value);
    }

    private ChatMessage? _messageToForward;

    public ObservableCollection<ChatItem> FilteredChats

    {
        get => _filteredChats;

        set => SetProperty(ref _filteredChats, value);

    }

    public ChatItem? SelectedChat

    {
        get => _selectedChat;
        set
        {
            if (SetProperty(ref _selectedChat, value))
            {
                IsChatSearchOpen = false;
                if (_selectedChat != null)
                {
                    IsReadingMode = false;

                    // Ensure avatar history is populated and deduplicated
                    if (_selectedChat.AvatarHistory.Count == 0 && !string.IsNullOrEmpty(_selectedChat.AvatarPath) && File.Exists(_selectedChat.AvatarPath))
                    {
                        _selectedChat.AvatarHistory.Add(_selectedChat.AvatarPath);
                    }
                    var diskAvatars = new List<string>();
                    if (!string.IsNullOrEmpty(_selectedChat.DeviceAddress))
                        diskAvatars.AddRange(AvatarManager.GetAvatarHistory(_selectedChat.DeviceAddress));
                    if (!string.IsNullOrEmpty(_selectedChat.PeerId))
                        diskAvatars.AddRange(AvatarManager.GetAvatarHistory(_selectedChat.PeerId));
                    if (!string.IsNullOrEmpty(_selectedChat.Username))
                        diskAvatars.AddRange(AvatarManager.GetAvatarHistory(_selectedChat.Username));

                    foreach (var a in diskAvatars)
                    {
                        if (!_selectedChat.AvatarHistory.Contains(a))
                        {
                            _selectedChat.AvatarHistory.Add(a);
                        }
                    }
                    _selectedChat.DeduplicateAvatarHistory();
                    _selectedChat.UpdateAvatarSegments();
                    _selectedChat.CurrentAvatarIndex = 0;

                    OnPropertyChanged(nameof(SharedMedia));
                    OnPropertyChanged(nameof(SharedMediaList));
                    OnPropertyChanged(nameof(SharedFiles));
                    OnPropertyChanged(nameof(SharedFileList));
                    OnPropertyChanged(nameof(SharedGifsList));
                    OnPropertyChanged(nameof(SharedAudio));
                    OnPropertyChanged(nameof(SharedMediaCount));
                    OnPropertyChanged(nameof(SharedFilesCount));
                    OnPropertyChanged(nameof(SharedGifsCount));
                    OnPropertyChanged(nameof(SharedAudioCount));
                    OnPropertyChanged(nameof(HasSharedMedia));
                    OnPropertyChanged(nameof(HasSharedFiles));
                    OnPropertyChanged(nameof(HasSharedGifs));
                    OnPropertyChanged(nameof(HasSharedAudio));

                    _ = _storageService.SaveChatsAsync(_allChats);

                    if (!_selectedChat.IsOnline && _selectedChat.ConnectionState != DeviceConnectionState.Connecting &&
                        !_selectedChat.PeerId.Equals("peer_prime_support", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = ConnectSelectedChatAsync();
                    }

                    RefreshDateHeadersAndPreviews(_selectedChat, Settings?.MyDisplayName ?? "");
                }
                else
                {
                    IsMediaDrawerOpen = false;
                }
                OnPropertyChanged(nameof(HasSelectedChat));
                CommandManager.InvalidateRequerySuggested();
            }
        }

    }

    public static void RefreshDateHeadersAndPreviews(ChatItem? chat, string myDisplayName = "")
    {
        if (chat == null || chat.Messages == null) return;
        DateTime? lastDate = null;
        for (int i = 0; i < chat.Messages.Count; i++)
        {
            var msg = chat.Messages[i];
            DateTime msgDate = msg.DateTimeLocal.Date;
            if (lastDate == null || msgDate != lastDate.Value)
            {
                msg.ShowDateHeader = true;
                msg.DateHeaderText = ChatMessage.FormatDateHeader(msg.DateTimeLocal);
                lastDate = msgDate;
            }
            else
            {
                msg.ShowDateHeader = false;
                msg.DateHeaderText = string.Empty;
            }
            msg.TryLoadLinkPreview();
            msg.UpdateReactionGroups(myDisplayName);
        }
        chat.UpdateMessageSpacers();
    }

    public static void PrepareMessage(ChatItem chat, ChatMessage msg, string myDisplayName = "")
    {
        if (chat.Messages.Count == 0)
        {
            msg.ShowDateHeader = true;
            msg.DateHeaderText = ChatMessage.FormatDateHeader(msg.DateTimeLocal);
        }
        else
        {
            var prevMsg = chat.Messages[chat.Messages.Count - 1];
            if (prevMsg.DateTimeLocal.Date != msg.DateTimeLocal.Date)
            {
                msg.ShowDateHeader = true;
                msg.DateHeaderText = ChatMessage.FormatDateHeader(msg.DateTimeLocal);
            }
            else
            {
                msg.ShowDateHeader = false;
                msg.DateHeaderText = string.Empty;
            }
        }
        if (msg.CollagePaths != null && msg.CollagePaths.Count > 1 && msg.CollageItems.Count == 0)
        {
            msg.RefreshCollageProperties();
        }
        msg.TryLoadLinkPreview();
        msg.UpdateReactionGroups(myDisplayName);
    }

    public async Task CheckForUpdatesAsync(bool silent)
    {
        if (IsCheckingUpdates || IsUpdatingApp) return;
        RunOnUIThread(() =>
        {
            IsCheckingUpdates = true;
            if (!silent) UpdateCheckStatusText = "Проверка обновлений и зеркал...";
        });

        try
        {
            var update = await Services.UpdateService.CheckForUpdatesAsync();
            RunOnUIThread(() =>
            {
                if (update != null)
                {
                    _pendingUpdateInfo = update;
                    AvailableUpdateVersion = update.TagName;
                    AvailableUpdateTitle = string.IsNullOrWhiteSpace(update.Title) ? $"Версия {update.TagName}" : update.Title;
                    HasAvailableUpdate = true;
                    if (!silent) IsUpdateBannerDismissed = false;
                    UpdateCheckStatusText = $"Доступно обновление: {update.TagName}";
                    StatusMessage = $"Доступно обновление {update.TagName}";
                }
                else
                {
                    HasAvailableUpdate = false;
                    UpdateCheckStatusText = "У вас установлена актуальная версия (v0.4 Patch 1)";
                    if (!silent)
                    {
                        StatusMessage = "У вас установлена актуальная версия";
                    }
                }
            });
        }
        catch (Exception ex)
        {
            App.Log($"[Update] Check error: {ex.Message}");
            RunOnUIThread(() =>
            {
                if (!silent) UpdateCheckStatusText = "Не удалось проверить обновления (проверьте сеть)";
            });
        }
        finally
        {
            RunOnUIThread(() => IsCheckingUpdates = false);
        }
    }

    public async Task DownloadAndApplyUpdateAsync()
    {
        if (_pendingUpdateInfo == null || IsUpdatingApp) return;
        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();
        var token = _updateCts.Token;

        RunOnUIThread(() =>
        {
            IsUpdatingApp = true;
            UpdateDownloadProgress = 0;
            UpdateCheckStatusText = $"Загрузка {_pendingUpdateInfo.TagName}: 0%";
            StatusMessage = $"Загрузка обновления {_pendingUpdateInfo.TagName}...";
        });

        try
        {
            var progress = new Progress<double>(pct => RunOnUIThread(() =>
            {
                UpdateDownloadProgress = pct;
                UpdateCheckStatusText = $"Загрузка {_pendingUpdateInfo?.TagName}: {pct:F0}%";
            }));
            string? downloadedPath = await Services.UpdateService.DownloadUpdateAsync(_pendingUpdateInfo, progress, token);
            if (!string.IsNullOrEmpty(downloadedPath))
            {
                RunOnUIThread(() =>
                {
                    UpdateCheckStatusText = "Установка обновления и перезапуск...";
                    StatusMessage = "Установка обновления...";
                    FlushStorageSync();
                    if (Services.UpdateService.LaunchSelfUpdateAndRestart(downloadedPath))
                    {
                        Application.Current?.Shutdown();
                    }
                    else
                    {
                        IsUpdatingApp = false;
                        UpdateCheckStatusText = "Ошибка запуска установщика обновления";
                    }
                });
            }
            else
            {
                RunOnUIThread(() =>
                {
                    IsUpdatingApp = false;
                    UpdateCheckStatusText = "Не удалось скачать обновление ни с одного зеркала";
                    StatusMessage = "Ошибка загрузки обновления";
                });
            }
        }
        catch (OperationCanceledException)
        {
            RunOnUIThread(() =>
            {
                IsUpdatingApp = false;
                UpdateDownloadProgress = 0;
                UpdateCheckStatusText = $"Загрузка отменена (доступно {_pendingUpdateInfo?.TagName})";
                StatusMessage = "Загрузка обновления остановлена";
            });
        }
        catch (Exception ex)
        {
            App.Log($"[Update] DownloadAndApply error: {ex.Message}");
            RunOnUIThread(() =>
            {
                IsUpdatingApp = false;
                UpdateCheckStatusText = "Ошибка при обновлении";
            });
        }
    }

    private void RefreshKeyMoments()
    {
        KeyMomentsItems.Clear();
        if (SelectedChat == null) return;

        string f = KeyMomentsFilter ?? "all";
        foreach (var m in SelectedChat.Messages.Reverse())
        {
            bool isPinned = m.Id == SelectedChat.PinnedMessageId;
            bool hasLink = !string.IsNullOrEmpty(m.Text) && (m.Text.Contains("http://", StringComparison.OrdinalIgnoreCase) || m.Text.Contains("https://", StringComparison.OrdinalIgnoreCase));
            bool hasMedia = m.IsPhoto || m.IsCollage || m.IsVideoNote || m.IsVoice || m.IsFile;
            bool hasReactions = m.HasReaction;

            bool match = f switch
            {
                "pinned" => isPinned,
                "links" => hasLink,
                "media" => hasMedia,
                "reactions" => hasReactions,
                _ => isPinned || hasLink || hasMedia || hasReactions
            };

            if (match) KeyMomentsItems.Add(m);
        }
    }

    public static string FormatMessageSummary(ChatMessage? msg)
    {
        if (msg == null) return string.Empty;
        if (msg.IsCollage) return string.IsNullOrWhiteSpace(msg.Text) ? "📷 Коллаж" : $"📷 {msg.Text}";
        if (msg.IsPhoto) return string.IsNullOrWhiteSpace(msg.Text) ? "📷 Фотография" : $"📷 {msg.Text}";
        if (msg.IsVideoNote) return "📹 Видеосообщение";
        if (msg.IsSingleVideo) return string.IsNullOrWhiteSpace(msg.Text) ? $"🎥 {msg.FileName ?? "Видео"}" : $"🎥 {msg.Text}";
        if (msg.IsVoice) return $"🎤 Голосовое сообщение ({msg.Duration})";
        if (msg.HasFileAttachmentCard) return string.IsNullOrWhiteSpace(msg.Text) ? $"📎 {msg.FileName ?? "Файл"}" : $"📎 {msg.Text}";
        return msg.Text ?? string.Empty;
    }

    public bool HasSelectedChat => SelectedChat != null;

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                ApplySearchFilter();
            }
        }
    }

    public bool IsSearchActive
    {
        get => _isSearchActive;
        set
        {
            if (SetProperty(ref _isSearchActive, value))
            {
                if (!value)
                {
                    SearchQuery = string.Empty;
                }
            }
        }
    }

    public bool HasInputText => !string.IsNullOrWhiteSpace(_inputMessageText);

    private bool _isRichFormattingActive;
    public bool IsRichFormattingActive
    {
        get => _isRichFormattingActive;
        set
        {
            if (SetProperty(ref _isRichFormattingActive, value))
            {
                OnPropertyChanged(nameof(ShouldShowFormatButton));
            }
        }
    }

    public bool ShouldShowFormatButton => IsRichFormattingActive || (!string.IsNullOrEmpty(_inputMessageText) && _inputMessageText.Split('\n').Length > 3);

    public string InputMessageText
    {
        get => _inputMessageText;
        set
        {
            if (SetProperty(ref _inputMessageText, value))
            {
                OnPropertyChanged(nameof(HasInputText));
                OnPropertyChanged(nameof(CanSendMessage));
                OnPropertyChanged(nameof(ShouldShowFormatButton));
                (SendMessageCommand as RelayCommand)?.NotifyCanExecuteChanged();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    NotifyTyping();
                }
                else
                {
                    SendMyActivityState("IDLE", true);
                }
            }
        }
    }

    public ChatMessage? ReplyMessage

    {
        get => _replyMessage;

        set

        {
            if (SetProperty(ref _replyMessage, value))

            {
                OnPropertyChanged(nameof(HasReply));

            }

        }

    }

    public bool HasReply => ReplyMessage != null;

    public bool IsSettingsOpen

    {
        get => _isSettingsOpen;

        set => SetProperty(ref _isSettingsOpen, value);

    }

    public bool IsMediaDrawerOpen

    {
        get => _isMediaDrawerOpen;

        set => SetProperty(ref _isMediaDrawerOpen, value);

    }

    public bool IsScanning

    {
        get => _isScanning;

        set => SetProperty(ref _isScanning, value);

    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, SanitizeStatusText(value));
    }

    public string SanitizeStatusText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return DeviceAnonymizer.MaskMacAddresses(text, id =>
        {
            var chat = FindChatByAddressOrPeer(id);
            if (chat != null && !DeviceAnonymizer.IsHardwareIdentifier(chat.DisplayName))
            {
                return chat.DisplayName;
            }
            return null;
        });
    }

    public ChatItem? FindChatByAddressOrPeer(string? addressOrPeer, string? displayName = null)
    {
        if (string.IsNullOrWhiteSpace(addressOrPeer) && string.IsNullOrWhiteSpace(displayName))
            return null;

        string norm = !string.IsNullOrWhiteSpace(addressOrPeer)
            ? BluetoothRfcommService.NormalizeMacAddress(addressOrPeer)
            : string.Empty;

        string resolvedHw = !string.IsNullOrWhiteSpace(addressOrPeer)
            ? _bluetoothService.ResolveHardwareAddress(addressOrPeer)
            : string.Empty;
        string normResolvedHw = !string.IsNullOrWhiteSpace(resolvedHw)
            ? BluetoothRfcommService.NormalizeMacAddress(resolvedHw)
            : string.Empty;

        string resolvedPeer = !string.IsNullOrWhiteSpace(addressOrPeer)
            ? _bluetoothService.ResolvePeerId(addressOrPeer)
            : string.Empty;

        string companionIp = !string.IsNullOrWhiteSpace(addressOrPeer)
            ? _companionService.ResolveHardwareAddress(addressOrPeer)
            : string.Empty;
        string companionPeer = !string.IsNullOrWhiteSpace(addressOrPeer)
            ? _companionService.ResolvePeerId(addressOrPeer)
            : string.Empty;

        // 1. Strict address/peer matching when addressOrPeer is provided
        if (!string.IsNullOrWhiteSpace(addressOrPeer))
        {
            foreach (var chat in _allChats)
            {
                // Exact PeerId match
                if (chat.PeerId.Equals(addressOrPeer, StringComparison.OrdinalIgnoreCase))
                    return chat;

                // Exact DeviceAddress match
                if (!string.IsNullOrWhiteSpace(chat.DeviceAddress) &&
                    chat.DeviceAddress.Equals(addressOrPeer, StringComparison.OrdinalIgnoreCase))
                    return chat;

                // Resolved PeerId match
                if (!string.IsNullOrWhiteSpace(resolvedPeer) &&
                    chat.PeerId.Equals(resolvedPeer, StringComparison.OrdinalIgnoreCase))
                    return chat;

                if (!string.IsNullOrWhiteSpace(companionPeer) &&
                    chat.PeerId.Equals(companionPeer, StringComparison.OrdinalIgnoreCase))
                    return chat;

                // Normalized MAC match with chat.DeviceAddress or chat.PeerId
                if (!string.IsNullOrWhiteSpace(norm))
                {
                    if (!string.IsNullOrWhiteSpace(chat.DeviceAddress) &&
                        BluetoothRfcommService.NormalizeMacAddress(chat.DeviceAddress).Equals(norm, StringComparison.OrdinalIgnoreCase))
                        return chat;

                    if (BluetoothRfcommService.NormalizeMacAddress(chat.PeerId).Equals(norm, StringComparison.OrdinalIgnoreCase))
                        return chat;
                }

                // Resolved hardware address match
                if (!string.IsNullOrWhiteSpace(normResolvedHw))
                {
                    if (!string.IsNullOrWhiteSpace(chat.DeviceAddress) &&
                        BluetoothRfcommService.NormalizeMacAddress(chat.DeviceAddress).Equals(normResolvedHw, StringComparison.OrdinalIgnoreCase))
                        return chat;

                    string chatResolvedHw = BluetoothRfcommService.NormalizeMacAddress(_bluetoothService.ResolveHardwareAddress(chat.PeerId));
                    if (!string.IsNullOrWhiteSpace(chatResolvedHw) && chatResolvedHw.Equals(normResolvedHw, StringComparison.OrdinalIgnoreCase))
                        return chat;
                }

                // Companion Wi-Fi IP match
                if (!string.IsNullOrWhiteSpace(companionIp) &&
                    !string.IsNullOrWhiteSpace(chat.DeviceAddress) &&
                    chat.DeviceAddress.Equals(companionIp, StringComparison.OrdinalIgnoreCase))
                    return chat;

                // Match by Username
                if (!string.IsNullOrWhiteSpace(chat.Username) &&
                    !IsGenericDeviceName(chat.Username) &&
                    chat.Username.Equals(addressOrPeer, StringComparison.OrdinalIgnoreCase))
                    return chat;
            }
        }

        // 2. Display name or username match if no hardware address hit
        if (!string.IsNullOrWhiteSpace(displayName) &&
            !IsStatusKeyword(displayName) &&
            !IsGenericDeviceName(displayName))
        {
            foreach (var chat in _allChats)
            {
                if (chat.DisplayName.Equals(displayName, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(chat.Username) && chat.Username.Equals(displayName, StringComparison.OrdinalIgnoreCase)))
                {
                    return chat;
                }
            }
        }

        return null;
    }

    private static bool IsGenericDeviceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        string n = name.Trim().ToLowerInvariant();
        return n.StartsWith("собеседник") ||
               n.StartsWith("устройство") ||
               n.StartsWith("телефон") ||
               n.StartsWith("prime телефон") ||
               n.StartsWith("prime user") ||
               n.StartsWith("связь") ||
               n.StartsWith("android") ||
               n.StartsWith("galaxy") ||
               n.StartsWith("redmi") ||
               n.StartsWith("xiaomi") ||
               n.StartsWith("pixel") ||
               n.StartsWith("iphone") ||
               n.StartsWith("huawei") ||
               n.StartsWith("honor");
    }

    private void MergeChats(ChatItem target, ChatItem source)
    {
        if (target == null || source == null || ReferenceEquals(target, source)) return;

        foreach (var msg in source.Messages)
        {
            if (!target.Messages.Any(m => m.Id == msg.Id || 
                (!string.IsNullOrEmpty(m.Text) && m.Text == msg.Text && m.FormattedTime == msg.FormattedTime && m.IsFromMe == msg.IsFromMe)))
            {
                target.Messages.Add(msg);
            }
        }

        if (!string.IsNullOrWhiteSpace(source.DeviceAddress) && (string.IsNullOrWhiteSpace(target.DeviceAddress) || target.DeviceAddress == target.PeerId))
        {
            target.DeviceAddress = source.DeviceAddress;
        }

        if (!string.IsNullOrWhiteSpace(target.DeviceAddress) && !string.IsNullOrWhiteSpace(target.PeerId))
        {
            _bluetoothService.RegisterPeerAddress(target.PeerId, target.DeviceAddress);
        }

        if (!target.HasAvatar && source.HasAvatar)
        {
            target.AvatarPath = source.AvatarPath;
        }

        if ((DeviceAnonymizer.IsHardwareIdentifier(target.DisplayName) || target.DisplayName.StartsWith("Собеседник")) &&
            !string.IsNullOrWhiteSpace(source.DisplayName) && !DeviceAnonymizer.IsHardwareIdentifier(source.DisplayName) && !source.DisplayName.StartsWith("Собеседник"))
        {
            target.DisplayName = source.DisplayName;
        }

        if (string.IsNullOrWhiteSpace(target.LastMessage) && !string.IsNullOrWhiteSpace(source.LastMessage))
        {
            target.LastMessage = source.LastMessage;
            target.LastMessageTime = source.LastMessageTime;
        }
    }

    public AppSettings Settings
    {
        get => _settings;
        set
        {
            if (SetProperty(ref _settings, value))
            {
                if (_settings != null)
                {
                    _settings.PropertyChanged += async (s, e) =>
                    {
                        CheckForPendingSettingsChanges();
                        if (e.PropertyName == nameof(AppSettings.AvatarCornerRadiusPercent))
                        {
                            OnPropertyChanged(nameof(CanResetAvatarRadius));
                        }
                        else if (e.PropertyName == nameof(AppSettings.BubbleRadius))
                        {
                            OnPropertyChanged(nameof(CanResetBubbleRadius));
                        }
                        else if (e.PropertyName == nameof(AppSettings.WallpaperOpacity))
                        {
                            OnPropertyChanged(nameof(CanResetWallpaperOpacity));
                        }
                        else if (e.PropertyName == nameof(AppSettings.VideoNoteRadiusPercent))
                        {
                            OnPropertyChanged(nameof(CanResetVideoNoteRadius));
                        }
                        else if (e.PropertyName == nameof(AppSettings.SoundEffectsVolume))
                        {
                            OnPropertyChanged(nameof(CanResetSoundVolume));
                        }
                        else if (e.PropertyName == nameof(AppSettings.AccentColorHex))
                        {
                            OnPropertyChanged(nameof(CanResetAccentColor));
                        }
                        else if (e.PropertyName == nameof(AppSettings.ChatWallpaperPath))
                        {
                            OnPropertyChanged(nameof(CanResetWallpaper));
                        }
                        try { await _storageService.SaveSettingsAsync(_settings); } catch {}
                    };
                }
            }
        }
    }

    private string _initialSettingsSnapshot = "";
    private bool _hasPendingSettingsChanges;
    public bool HasPendingSettingsChanges
    {
        get => _hasPendingSettingsChanges;
        set => SetProperty(ref _hasPendingSettingsChanges, value);
    }

    public void CaptureSettingsSnapshot()
    {
        _initialSettingsSnapshot = GetSettingsSnapshot();
        RunOnUIThread(() =>
        {
            HasPendingSettingsChanges = false;
        });
    }

    public async Task ApplyAndSaveSettingsAsync(bool updateSnapshot = true)
    {
        try
        {
            await _storageService.SaveSettingsAsync(Settings);

            // Apply Theme & Accent Color & Acrylic DWM
            ThemeManager.ApplyTheme(Settings.ThemeMode, Settings.AccentColorHex);

            // Apply Screenshot Protection to all open windows
            if (Application.Current != null)
            {
                foreach (Window win in Application.Current.Windows)
                {
                    SecurityManager.SetScreenshotProtection(win, Settings.EnableScreenshotProtection);
                }
            }

            // Refresh UI bindings and corner radiuses
            OnPropertyChanged(nameof(Settings));
            OnPropertyChanged(nameof(CanResetAvatarRadius));
            OnPropertyChanged(nameof(CanResetBubbleRadius));
            OnPropertyChanged(nameof(CanResetWallpaperOpacity));
            OnPropertyChanged(nameof(CanResetVideoNoteRadius));
            OnPropertyChanged(nameof(CanResetSoundVolume));
            OnPropertyChanged(nameof(CanResetAccentColor));
            OnPropertyChanged(nameof(CanResetWallpaper));
            OnPropertyChanged(nameof(BubbleCornerRadius));
            OnPropertyChanged(nameof(AvatarCornerRadius));
            OnPropertyChanged(nameof(HeaderAvatarCornerRadius));
            OnPropertyChanged(nameof(DrawerAvatarCornerRadius));
            OnPropertyChanged(nameof(PreviewAvatarCornerRadius));
            OnPropertyChanged(nameof(VideoNoteCornerRadius));
            OnPropertyChanged(nameof(VideoNoteChatCornerRadius));
            OnPropertyChanged(nameof(MyDisplayName));
            OnPropertyChanged(nameof(MyUsername));
            OnPropertyChanged(nameof(IsDarkThemeSelected));
            OnPropertyChanged(nameof(IsLightThemeSelected));
            OnPropertyChanged(nameof(IsSystemTheme));
            OnPropertyChanged(nameof(IsDarkTheme));
            OnPropertyChanged(nameof(LaunchAtStartup));

            if (updateSnapshot)
            {
                CaptureSettingsSnapshot();
            }

            _ = Task.Run(async () =>
            {
                try { await BroadcastMyProfileAndAvatarAsync(); } catch { }
            });

            StatusMessage = "Настройки успешно сохранены и применены";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка сохранения настроек: {ex.Message}";
        }
    }

    public void CheckForPendingSettingsChanges()
    {
        string current = GetSettingsSnapshot();
        bool changed = !string.IsNullOrEmpty(_initialSettingsSnapshot) &&
                       !string.Equals(_initialSettingsSnapshot, current, StringComparison.Ordinal);
        RunOnUIThread(() =>
        {
            HasPendingSettingsChanges = changed;
        });
    }

    public void RevertSettingsToSnapshot()
    {
        if (string.IsNullOrEmpty(_initialSettingsSnapshot)) return;
        try
        {
            var original = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(_initialSettingsSnapshot);
            if (original != null)
            {
                Settings.MyDisplayName = original.MyDisplayName;
                Settings.MyUsername = original.MyUsername;
                Settings.MyAvatarPath = original.MyAvatarPath;
                Settings.ChatWallpaperPath = original.ChatWallpaperPath;
                Settings.WallpaperOpacity = original.WallpaperOpacity;
                Settings.AccentColorHex = original.AccentColorHex;
                Settings.ThemeMode = original.ThemeMode;
                Settings.EnableAcrylic = original.EnableAcrylic;
                Settings.EnableAnimations = original.EnableAnimations;
                Settings.AvatarCornerRadiusPercent = original.AvatarCornerRadiusPercent;
                Settings.BubbleRadius = original.BubbleRadius;
                Settings.VideoNoteRadiusPercent = original.VideoNoteRadiusPercent;
                Settings.PlayNotificationSounds = original.PlayNotificationSounds;
                Settings.PlayOutgoingSound = original.PlayOutgoingSound;
                Settings.PlayIncomingSound = original.PlayIncomingSound;
                Settings.PlayVoiceRecordSound = original.PlayVoiceRecordSound;
                Settings.SoundEffectsVolume = original.SoundEffectsVolume;
                Settings.ShowToastNotifications = original.ShowToastNotifications;
                Settings.ShowMessagePreviewInNotifications = original.ShowMessagePreviewInNotifications;
                Settings.MinimizeToTray = original.MinimizeToTray;
                Settings.EnableScreenshotProtection = original.EnableScreenshotProtection;
                Settings.MaskDeviceIdentifiers = original.MaskDeviceIdentifiers;
                Settings.LaunchAtStartup = original.LaunchAtStartup;
                Settings.CompanionPort = original.CompanionPort;
                Settings.AutoConnectBluetooth = original.AutoConnectBluetooth;
                Settings.SearchEngine = original.SearchEngine;
                Settings.UseInternalBrowser = original.UseInternalBrowser;
                Settings.BrowserEnableJs = original.BrowserEnableJs;
                Settings.BrowserEnableCookies = original.BrowserEnableCookies;
                Settings.BrowserDesktopMode = original.BrowserDesktopMode;
                Settings.BrowserToolbarLayout = original.BrowserToolbarLayout;

                ThemeManager.ApplyTheme(Settings.ThemeMode, Settings.AccentColorHex);

                OnPropertyChanged(nameof(Settings));
                OnPropertyChanged(nameof(UseInternalBrowser));
                OnPropertyChanged(nameof(SelectedSearchEngine));
                OnPropertyChanged(nameof(CurrentAccentHex));
                OnPropertyChanged(nameof(MyDisplayName));
                OnPropertyChanged(nameof(MyUsername));
                OnPropertyChanged(nameof(IsDarkThemeSelected));
                OnPropertyChanged(nameof(IsLightThemeSelected));
                OnPropertyChanged(nameof(IsSystemTheme));

                HasPendingSettingsChanges = false;
                StatusMessage = "Изменения отменены";
            }
        }
        catch { }
    }

    private string GetSettingsSnapshot()
    {
        try
        {
            return System.Text.Json.JsonSerializer.Serialize(_settings);
        }
        catch
        {
            return "";
        }
    }

    // Commands

    public ICommand SendMessageCommand { get; }
    private ChatMessage? _activeAudioMessage;
    public ChatMessage? ActiveAudioMessage
    {
        get => _activeAudioMessage;
        set
        {
            if (SetProperty(ref _activeAudioMessage, value))
            {
                OnPropertyChanged(nameof(IsMiniPlayerVisible));
                OnPropertyChanged(nameof(MiniPlayerTitle));
                OnPropertyChanged(nameof(MiniPlayerSubtitle));
            }
        }
    }

    public bool IsMiniPlayerVisible => _activeAudioMessage != null && !IsSidebarRailMode;
    public string MiniPlayerTitle => _activeAudioMessage == null
        ? string.Empty
        : (_activeAudioMessage.IsMusic ? (_activeAudioMessage.FileName ?? "Аудиозапись") : $"Голосовое · {_activeAudioMessage.Sender}");
    public string MiniPlayerSubtitle => _activeAudioMessage?.DisplayPlayTime ?? string.Empty;

    public ICommand ToggleMiniPlayerPlayCommand { get; }
    public ICommand CloseMiniPlayerCommand { get; }
    public ICommand CycleMiniPlayerSpeedCommand { get; }

    private bool _isChecklistDialogOpen;
    public bool IsChecklistDialogOpen
    {
        get => _isChecklistDialogOpen;
        set => SetProperty(ref _isChecklistDialogOpen, value);
    }

    private string _checklistDraftTitle = string.Empty;
    public string ChecklistDraftTitle
    {
        get => _checklistDraftTitle;
        set => SetProperty(ref _checklistDraftTitle, value);
    }

    private string _checklistDraftLines = string.Empty;
    public string ChecklistDraftLines
    {
        get => _checklistDraftLines;
        set => SetProperty(ref _checklistDraftLines, value);
    }

    public ICommand ToggleChecklistItemCommand { get; }
    public ICommand OpenChecklistDialogCommand { get; }
    public ICommand CloseChecklistDialogCommand { get; }
    public ICommand SendChecklistCommand { get; }
    public ICommand PickMyCoverCommand { get; }
    public ICommand ClearMyCoverCommand { get; }
    public ICommand SelectAvatarFrameCommand { get; }

    public ICommand ToggleRichFormattingCommand { get; }
    public ICommand InsertRichFormatCommand { get; }

    public ICommand AttachFileCommand { get; }

    public ICommand AttachPhotoCommand { get; }
    public ICommand AttachGifCommand { get; }

    private bool _isAttachmentTrayOpen;
    public bool IsAttachmentTrayOpen
    {
        get => _isAttachmentTrayOpen;
        set => SetProperty(ref _isAttachmentTrayOpen, value);
    }

    private PendingAttachment? _pendingAttachment;
    public PendingAttachment? PendingAttachment
    {
        get => _pendingAttachment;
        set
        {
            if (SetProperty(ref _pendingAttachment, value))
            {
                OnPropertyChanged(nameof(HasPendingAttachment));
                OnPropertyChanged(nameof(CanSendMessage));
                OnPropertyChanged(nameof(InputPlaceholderText));
                (SendMessageCommand as RelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }

    public bool HasPendingAttachment => PendingAttachment != null;

    public bool CanSendMessage => HasInputText || HasPendingAttachment;

    public string InputPlaceholderText => HasPendingAttachment 
        ? "Добавьте подпись к вложению..." 
        : "Напишите сообщение...";

    public ICommand CancelPendingAttachmentCommand { get; }

    public ICommand CancelReplyCommand { get; }

    public ICommand ReplyToMessageCommand { get; }

    public ICommand CopyMessageCommand { get; }

    public ICommand DeleteMessageCommand { get; }

    public ICommand ScanDevicesCommand { get; }

    public ICommand ConnectChatCommand { get; }

    public ICommand DisconnectChatCommand { get; }

    private bool _isReadingMode;
    public bool IsReadingMode
    {
        get => _isReadingMode;
        set
        {
            if (SetProperty(ref _isReadingMode, value))
            {
                OnPropertyChanged(nameof(ReadingModeButtonText));
                OnPropertyChanged(nameof(ReadingModeButtonIcon));
                OnPropertyChanged(nameof(ReadingModeToolTip));
                OnPropertyChanged(nameof(ReadingModeLucideKind));
            }
        }
    }
    public string ReadingModeButtonText => IsReadingMode ? "Соединиться" : "Чтение";
    public string ReadingModeButtonIcon => IsReadingMode ? "🔗" : "📖";
    public MahApps.Metro.IconPacks.PackIconLucideKind ReadingModeLucideKind =>
        IsReadingMode ? MahApps.Metro.IconPacks.PackIconLucideKind.Unlink : MahApps.Metro.IconPacks.PackIconLucideKind.BookOpen;
    public string ReadingModeToolTip => IsReadingMode ? "Восстановить соединение с собеседником" : "Режим чтения (принудительно отключить связь)";
    public ICommand ToggleReadingModeCommand { get; }

    public ICommand ToggleSettingsCommand { get; }
    public ICommand OpenSearchCommand { get; }
    public ICommand CloseSearchCommand { get; }
    public ICommand ToggleSearchCommand { get; }

    public ICommand ToggleMediaDrawerCommand { get; }

    public ICommand ConnectCompanionWifiCommand { get; }

    public ICommand ChangeAccentColorCommand { get; }
    public ICommand ApplyWindowsAccentColorCommand { get; }
    public ICommand OpenBrowserCommand { get; }

    private ObservableCollection<string> _quickReactions = new();
    public ObservableCollection<string> QuickReactions
    {
        get => _quickReactions;
        set => SetProperty(ref _quickReactions, value);
    }

    public bool IsWindowsSystemAccentSelected =>
        !string.IsNullOrEmpty(WindowsSystemAccentHex) &&
        string.Equals(Settings?.AccentColorHex, WindowsSystemAccentHex, StringComparison.OrdinalIgnoreCase);

    public string CurrentAccentHex => Settings?.AccentColorHex ?? "#4D9FFF";

    public ICommand ChangeContactAvatarCommand { get; }

    public ICommand ChangeMyAvatarCommand { get; }
    public ICommand SelectPresetAvatarCommand { get; }
    public ICommand ResetMyAvatarCommand { get; }
    public ICommand BroadcastProfileCommand { get; }
    public ICommand ClearMediaCacheCommand { get; }
    public ICommand ClearAllChatsCommand { get; }
    public ICommand OpenStorageFolderCommand { get; }
    public ICommand ToggleThemeCommand { get; }

    private string _mediaCacheSizeText = "0 КБ";
    public string MediaCacheSizeText
    {
        get => _mediaCacheSizeText;
        set => SetProperty(ref _mediaCacheSizeText, value);
    }

    public CornerRadius BubbleCornerRadius => new(Settings.BubbleRadius);
    public int BubbleRadius
    {
        get => Settings.BubbleRadius;
        set
        {
            if (Settings.BubbleRadius != value)
            {
                Settings.BubbleRadius = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BubbleCornerRadius));
                _ = _storageService.SaveSettingsAsync(Settings);
            }
        }
    }

    public CornerRadius AvatarCornerRadius => new(42.0 * Settings.AvatarCornerRadiusPercent / 100.0);

    public CornerRadius HeaderAvatarCornerRadius => new(38.0 * Settings.AvatarCornerRadiusPercent / 100.0);

    public CornerRadius DrawerAvatarCornerRadius => new(72.0 * Settings.AvatarCornerRadiusPercent / 100.0);

    public CornerRadius PreviewAvatarCornerRadius => new(64.0 * Settings.AvatarCornerRadiusPercent / 100.0);

    public bool CanResetAvatarRadius => Settings.AvatarCornerRadiusPercent != 15;
    public bool CanResetBubbleRadius => Settings.BubbleRadius != 16;

    public bool LaunchAtStartup
    {
        get => Settings.LaunchAtStartup;
        set
        {
            if (Settings.LaunchAtStartup != value)
            {
                Settings.LaunchAtStartup = value;
                OnPropertyChanged();
                UpdateAutostartRegistry(value);
                _ = _storageService.SaveSettingsAsync(Settings);
            }
        }
    }

    private static void UpdateAutostartRegistry(bool enable)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key != null)
            {
                if (enable)
                {
                    string? currentModule = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                    if (!string.IsNullOrEmpty(currentModule) && File.Exists(currentModule))
                    {
                        key.SetValue("PrimeDesktop", $"\"{currentModule}\"");
                    }
                }
                else
                {
                    key.DeleteValue("PrimeDesktop", throwOnMissingValue: false);
                }
            }
        }
        catch { }
    }
    public bool CanResetWallpaperOpacity => Math.Abs(Settings.WallpaperOpacity - 0.35) > 0.001;
    public bool CanResetVideoNoteRadius => Settings.VideoNoteRadiusPercent != 50;
    public bool CanResetSoundVolume => Settings.SoundEffectsVolume != 80;
    public bool CanResetAccentColor => !string.Equals(Settings.AccentColorHex, "#4D9FFF", StringComparison.OrdinalIgnoreCase);
        public bool CanResetWallpaper => !string.IsNullOrEmpty(Settings.ChatWallpaperPath);

    private string _windowsSystemAccentHex = ThemeManager.GetWindowsSystemAccentHex();
    public string WindowsSystemAccentHex
    {
        get => _windowsSystemAccentHex;
        set
        {
            if (SetProperty(ref _windowsSystemAccentHex, value))
            {
                OnPropertyChanged(nameof(IsWindowsSystemAccentSelected));
            }
        }
    }

    private string _customAccentHexInput = "#4D9FFF";
    public string CustomAccentHexInput
    {
        get => _customAccentHexInput;
        set
        {
            if (SetProperty(ref _customAccentHexInput, value))
            {
                OnPropertyChanged(nameof(CustomAccentPreviewBrush));
                OnPropertyChanged(nameof(IsCustomAccentHexValid));
            }
        }
    }

    public Brush CustomAccentPreviewBrush
    {
        get
        {
            try
            {
                string hex = _customAccentHexInput?.Trim() ?? "";
                if (!hex.StartsWith("#")) hex = "#" + hex;
                if (hex.Length == 7 || hex.Length == 9)
                {
                    var color = (Color)ColorConverter.ConvertFromString(hex);
                    return new SolidColorBrush(color);
                }
            }
            catch { }
            return Application.Current?.Resources["AccentBrush"] as Brush ?? Brushes.DodgerBlue;
        }
    }

    public bool IsCustomAccentHexValid
    {
        get
        {
            string hex = _customAccentHexInput?.Trim() ?? "";
            if (!hex.StartsWith("#")) hex = "#" + hex;
            return System.Text.RegularExpressions.Regex.IsMatch(hex, @"^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$");
        }
    }

    public int AvatarCornerRadiusPercent

    {
        get => Settings.AvatarCornerRadiusPercent;

        set

        {
            if (Settings.AvatarCornerRadiusPercent != value)

            {
                Settings.AvatarCornerRadiusPercent = value;

                OnPropertyChanged();

                OnPropertyChanged(nameof(AvatarCornerRadius));

                OnPropertyChanged(nameof(HeaderAvatarCornerRadius));

                OnPropertyChanged(nameof(DrawerAvatarCornerRadius));

                OnPropertyChanged(nameof(PreviewAvatarCornerRadius));

                _ = _storageService.SaveSettingsAsync(Settings);

            }

        }

    }

    // --- Android Parity: Settings Properties & Commands ---
    private System.Threading.CancellationTokenSource? _profileBroadcastCts;

    public string MyDisplayName
    {
        get => Settings.MyDisplayName;
        set
        {
            if (Settings.MyDisplayName != value)
            {
                Settings.MyDisplayName = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Settings));
                DebounceSaveAndBroadcastProfile();
            }
        }
    }

    public string MyUsername
    {
        get => Settings.MyUsername;
        set
        {
            if (Settings.MyUsername != value)
            {
                Settings.MyUsername = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Settings));
                DebounceSaveAndBroadcastProfile();
            }
        }
    }

    public string MyBio
    {
        get => Settings.MyBio;
        set
        {
            if (Settings.MyBio != value)
            {
                Settings.MyBio = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Settings));
                DebounceSaveAndBroadcastProfile();
            }
        }
    }

    private void DebounceSaveAndBroadcastProfile()
    {
        _profileBroadcastCts?.Cancel();
        _profileBroadcastCts = new System.Threading.CancellationTokenSource();
        var token = _profileBroadcastCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1000, token);
                if (!token.IsCancellationRequested)
                {
                    await _storageService.SaveSettingsAsync(Settings);
                    CaptureSettingsSnapshot();
                    await BroadcastMyProfileAndAvatarAsync();
                }
            }
            catch { }
        }, token);
    }

    public bool UseInternalBrowser
    {
        get => Settings?.UseInternalBrowser ?? true;
        set
        {
            if (Settings != null && Settings.UseInternalBrowser != value)
            {
                Settings.UseInternalBrowser = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Settings));
                CheckForPendingSettingsChanges();
                StatusMessage = value ? "Встроенный браузер (ожидает применения)" : "Системный браузер (ожидает применения)";
            }
        }
    }

    public string[] SearchEngines => new[] { "Google", "Яндекс", "DuckDuckGo", "Bing" };
    public string SelectedSearchEngine
    {
        get => Settings.SearchEngine;
        set
        {
            if (Settings.SearchEngine != value)
            {
                Settings.SearchEngine = value;
                OnPropertyChanged();
                _ = _storageService.SaveSettingsAsync(Settings);
            }
        }
    }
    public ICommand ClearBrowserCacheCommand { get; }

    public int VideoNoteRadiusPercent
    {
        get => Settings.VideoNoteRadiusPercent;
        set
        {
            if (Settings.VideoNoteRadiusPercent != value)
            {
                Settings.VideoNoteRadiusPercent = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(VideoNoteCornerRadius));
                OnPropertyChanged(nameof(VideoNoteChatCornerRadius));
                _ = _storageService.SaveSettingsAsync(Settings);
            }
        }
    }
    public CornerRadius VideoNoteCornerRadius => new(50.0 * Settings.VideoNoteRadiusPercent / 100.0);
    public CornerRadius VideoNoteChatCornerRadius => new(95.0 * Settings.VideoNoteRadiusPercent / 50.0);

    private bool _cbStoragePhotos = true;
    public bool CbStoragePhotos { get => _cbStoragePhotos; set { SetProperty(ref _cbStoragePhotos, value); UpdateClearButtonText(); } }

    private bool _cbStorageVideos = true;
    public bool CbStorageVideos { get => _cbStorageVideos; set { SetProperty(ref _cbStorageVideos, value); UpdateClearButtonText(); } }

    private bool _cbStorageAudio = true;
    public bool CbStorageAudio { get => _cbStorageAudio; set { SetProperty(ref _cbStorageAudio, value); UpdateClearButtonText(); } }

    private bool _cbStorageGifs = true;
    public bool CbStorageGifs { get => _cbStorageGifs; set { SetProperty(ref _cbStorageGifs, value); UpdateClearButtonText(); } }

    private bool _cbStorageFiles = true;
    public bool CbStorageFiles { get => _cbStorageFiles; set { SetProperty(ref _cbStorageFiles, value); UpdateClearButtonText(); } }

    private bool _cbStorageAvatars = true;
    public bool CbStorageAvatars { get => _cbStorageAvatars; set { SetProperty(ref _cbStorageAvatars, value); UpdateClearButtonText(); } }

    private bool _cbStorageCache = true;
    public bool CbStorageCache { get => _cbStorageCache; set { SetProperty(ref _cbStorageCache, value); UpdateClearButtonText(); } }

    private string _storagePhotosText = "0 ф. (0 Б)";
    public string StoragePhotosText { get => _storagePhotosText; set => SetProperty(ref _storagePhotosText, value); }

    private string _storageVideosText = "0 ф. (0 Б)";
    public string StorageVideosText { get => _storageVideosText; set => SetProperty(ref _storageVideosText, value); }

    private string _storageAudioText = "0 ф. (0 Б)";
    public string StorageAudioText { get => _storageAudioText; set => SetProperty(ref _storageAudioText, value); }

    private string _storageGifsText = "0 ф. (0 Б)";
    public string StorageGifsText { get => _storageGifsText; set => SetProperty(ref _storageGifsText, value); }

    private string _storageFilesText = "0 ф. (0 Б)";
    public string StorageFilesText { get => _storageFilesText; set => SetProperty(ref _storageFilesText, value); }

    private string _storageAvatarsText = "0 ф. (0 Б)";
    public string StorageAvatarsText { get => _storageAvatarsText; set => SetProperty(ref _storageAvatarsText, value); }

    private string _storageCacheText = "0 ф. (0 Б)";
    public string StorageCacheText { get => _storageCacheText; set => SetProperty(ref _storageCacheText, value); }

    private string _storageTotalText = "Занято: 0 Б (0 файлов)";
    public string StorageTotalText { get => _storageTotalText; set => SetProperty(ref _storageTotalText, value); }

    private string _clearSelectedStorageText = "Очистить выбранное";
    public string ClearSelectedStorageText { get => _clearSelectedStorageText; set => SetProperty(ref _clearSelectedStorageText, value); }

    public ICommand ToggleSelectAllStorageCommand { get; }
    public ICommand ClearSelectedStorageCommand { get; }

    public int ThanksHeartCount => Settings.ThanksHeartCount;
    public ICommand SendHeartCommand { get; }

    public string SelectedThemeMode
    {
        get => Settings.ThemeMode ?? "system";
        set
        {
            if (Settings.ThemeMode != value)
            {
                ApplyThemeSelection(value);
            }
        }
    }

    public bool IsDarkTheme => Settings.DarkTheme;

    public bool IsDarkThemeSelected
    {
        get => Settings.ThemeMode == "dark";
        set
        {
            if (value) ApplyThemeSelection("dark");
        }
    }

    public bool IsBubbleStyleClassic
    {
        get => string.IsNullOrWhiteSpace(Settings.BubbleStyle) || Settings.BubbleStyle == "Classic";
        set { if (value) SetBubbleStyle("Classic"); }
    }

    public bool IsBubbleStyleGlass
    {
        get => Settings.BubbleStyle == "Glass";
        set { if (value) SetBubbleStyle("Glass"); }
    }

    public bool IsBubbleStyleOutlined
    {
        get => Settings.BubbleStyle == "Outlined";
        set { if (value) SetBubbleStyle("Outlined"); }
    }

    private void SetBubbleStyle(string style)
    {
        Settings.BubbleStyle = style;
        OnPropertyChanged(nameof(IsBubbleStyleClassic));
        OnPropertyChanged(nameof(IsBubbleStyleGlass));
        OnPropertyChanged(nameof(IsBubbleStyleOutlined));
        _ = _storageService.SaveSettingsAsync(Settings);
    }

    public bool IsLightThemeSelected
    {
        get => Settings.ThemeMode == "light";
        set
        {
            if (value) ApplyThemeSelection("light");
        }
    }

    public bool IsSystemTheme
    {
        get => string.IsNullOrEmpty(Settings.ThemeMode) || Settings.ThemeMode == "system";
        set
        {
            if (value) ApplyThemeSelection("system");
        }
    }

    public ICommand SetThemeModeCommand { get; }

    public void ApplyThemeSelection(string mode)
    {
        Settings.ThemeMode = mode;
        Settings.DarkTheme = (mode == "dark") || (mode == "system" && ThemeManager.GetSystemIsDark());
        ThemeManager.ApplyTheme(mode, Settings.AccentColorHex);
        _ = _storageService.SaveSettingsAsync(Settings);

        OnPropertyChanged(nameof(SelectedThemeMode));
        OnPropertyChanged(nameof(IsDarkThemeSelected));
        OnPropertyChanged(nameof(IsLightThemeSelected));
        OnPropertyChanged(nameof(IsSystemTheme));
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(Settings));

        StatusMessage = mode switch
        {
            "dark" => "Включена тёмная тема",
            "light" => "Включена светлая тема",
            _ => "Включена системная (адаптивная) тема"
        };
    }
    public ICommand OpenGithubCommand { get; }
    public ICommand OpenDevGithubCommand { get; }
    private Services.AppUpdateInfo? _pendingUpdateInfo;
    private bool _hasAvailableUpdate;
    public bool HasAvailableUpdate
    {
        get => _hasAvailableUpdate;
        set
        {
            if (_hasAvailableUpdate != value)
            {
                _hasAvailableUpdate = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsUpdateBannerVisible));
            }
        }
    }

    private bool _isUpdateBannerDismissed;
    public bool IsUpdateBannerDismissed
    {
        get => _isUpdateBannerDismissed;
        set
        {
            if (_isUpdateBannerDismissed != value)
            {
                _isUpdateBannerDismissed = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsUpdateBannerVisible));
            }
        }
    }

    public bool IsUpdateBannerVisible => HasAvailableUpdate && !IsUpdateBannerDismissed && !IsSidebarRailMode;

    private string _availableUpdateVersion = string.Empty;
    public string AvailableUpdateVersion
    {
        get => _availableUpdateVersion;
        set { _availableUpdateVersion = value; OnPropertyChanged(); }
    }

    private string _availableUpdateTitle = string.Empty;
    public string AvailableUpdateTitle
    {
        get => _availableUpdateTitle;
        set { _availableUpdateTitle = value; OnPropertyChanged(); }
    }

    private bool _isCheckingUpdates;
    public bool IsCheckingUpdates
    {
        get => _isCheckingUpdates;
        set { _isCheckingUpdates = value; OnPropertyChanged(); }
    }

    private bool _isUpdatingApp;
    public bool IsUpdatingApp
    {
        get => _isUpdatingApp;
        set { _isUpdatingApp = value; OnPropertyChanged(); }
    }

    private double _updateDownloadProgress;
    public double UpdateDownloadProgress
    {
        get => _updateDownloadProgress;
        set
        {
            if (_updateDownloadProgress != value)
            {
                _updateDownloadProgress = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(UpdateDownloadPercentText));
            }
        }
    }

    public string UpdateDownloadPercentText => $"{UpdateDownloadProgress:F0}%";

    private string _updateCheckStatusText = "Prime Messenger v0.4 Patch 1";
    public string UpdateCheckStatusText
    {
        get => _updateCheckStatusText;
        set { _updateCheckStatusText = value; OnPropertyChanged(); }
    }

    private CancellationTokenSource? _updateCts;

    public ICommand CheckUpdatesCommand { get; }
    public ICommand InstallUpdateCommand { get; }
    public ICommand CancelUpdateCommand { get; }
    public ICommand DismissUpdateBannerCommand { get; }

    public ICommand SaveSettingsCommand { get; }

    public ICommand DeleteChatCommand { get; }

    public ICommand DeleteSelectedChatCommand { get; }

    private bool _isRecordingVoice;

    public bool IsRecordingVoice

    {
        get => _isRecordingVoice;

        set => SetProperty(ref _isRecordingVoice, value);

    }

    public ICommand ToggleVoiceRecordCommand { get; }

    public ICommand PlayVoiceMessageCommand { get; }
    public ICommand SeekVoiceMessageCommand { get; }
    public ICommand ToggleVoiceSpeedCommand { get; }
    public ICommand TestNotificationSoundCommand { get; }
    public ICommand ToggleMuteChatCommand { get; }
    public ICommand MarkChatAsReadCommand { get; }
    public ICommand SetChatFilterCommand { get; }
    public ICommand TogglePinChatCommand { get; }
    public ICommand ToggleArchiveChatCommand { get; }
    public ICommand PinMessageCommand { get; }
    public ICommand UnpinMessageCommand { get; }
    public ICommand ToggleChatSearchCommand { get; }
    public ICommand CloseChatSearchCommand { get; }
    public ICommand NextChatSearchMatchCommand { get; }
    public ICommand PrevChatSearchMatchCommand { get; }
    public ICommand ConfirmForwardToChatCommand { get; }
    public ICommand CloseForwardDialogCommand { get; }
    public ICommand ClearChatMessagesCommand { get; }
    public ICommand CopyChatInfoCommand { get; }

    private bool _isPhotoViewerOpen;

    public bool IsPhotoViewerOpen

    {
        get => _isPhotoViewerOpen;

        set => SetProperty(ref _isPhotoViewerOpen, value);

    }

    private string? _viewedPhotoPath;

    public string? ViewedPhotoPath

    {
        get => _viewedPhotoPath;

        set => SetProperty(ref _viewedPhotoPath, value);

    }

    public bool IsKeyMomentsOpen
    {
        get => _isKeyMomentsOpen;
        set { _isKeyMomentsOpen = value; OnPropertyChanged(); }
    }
    private bool _isKeyMomentsOpen;

    public string KeyMomentsFilter
    {
        get => _keyMomentsFilter;
        set { _keyMomentsFilter = value; OnPropertyChanged(); RefreshKeyMoments(); }
    }
    private string _keyMomentsFilter = "all";

    public ObservableCollection<ChatMessage> KeyMomentsItems { get; } = new();
    public event Action<string>? RequestScrollToMessage;

    public ICommand OpenPhotoViewerCommand { get; }
    public ICommand ViewMyAvatarCommand { get; }

    public ICommand ClosePhotoViewerCommand { get; }
    public ICommand OpenKeyMomentsCommand { get; }
    public ICommand CloseKeyMomentsCommand { get; }
    public ICommand SetKeyMomentsFilterCommand { get; }
    public ICommand JumpToKeyMomentCommand { get; }

    public ICommand SaveViewedPhotoCommand { get; }

    public ICommand CopyViewedPhotoCommand { get; }

    public ICommand ChangeWallpaperCommand { get; }

    public ICommand ResetWallpaperCommand { get; }
    public ICommand ResetAvatarRadiusCommand { get; }
    public ICommand ResetBubbleRadiusCommand { get; }
    public ICommand ResetWallpaperOpacityCommand { get; }
    public ICommand ResetVideoNoteRadiusCommand { get; }
    public ICommand ResetSoundVolumeCommand { get; }
        public ICommand ResetAccentColorCommand { get; }
    public ICommand ApplyCustomAccentColorCommand { get; }
    public ICommand PickEyedropperColorCommand { get; }

    public ICommand CloseActiveChatCommand { get; }

    public ICommand QuickReactionCommand { get; }

    public ICommand SetReactionCommand { get; }

    public ICommand ToggleReactionCommand { get; }

    public ICommand OpenDeviceDiscoveryCommand { get; }

    public ICommand CloseDeviceDiscoveryCommand { get; }

    public ICommand StartChatWithDiscoveredCommand { get; }

    public ICommand SelectProfileTabCommand { get; }

    public ICommand SelectSettingsTabCommand { get; }

    public ICommand EditMessageCommand { get; }

    public ICommand CancelEditCommand { get; }

    public ICommand ForwardMessageCommand { get; }

    public ICommand SaveAttachmentCommand { get; }

    public ICommand OpenPhotoEditorCommand { get; }

    public ICommand OpenFileAttachmentCommand { get; }

    public ICommand OpenFileCommand { get; }

    public ICommand OpenFileLocationCommand { get; }

    public ICommand NextContactAvatarCommand { get; }

    public ICommand PrevContactAvatarCommand { get; }

    public ICommand DeleteContactAvatarCommand { get; }

    private ChatMessage? _editingMessage;

    public ChatMessage? EditingMessage

    {
        get => _editingMessage;

        set

        {
            if (SetProperty(ref _editingMessage, value))

            {
                OnPropertyChanged(nameof(IsEditingMessage));

            }

        }

    }

    public bool IsEditingMessage => EditingMessage != null;

    private ChatMessage? _contextMenuMessage;

    public ChatMessage? ContextMenuMessage

    {
        get => _contextMenuMessage;

        set => SetProperty(ref _contextMenuMessage, value);

    }

    private int _selectedSettingsTab = 0;
    public int SelectedSettingsTab
    {
        get => _selectedSettingsTab;
        set => SetProperty(ref _selectedSettingsTab, value);
    }

    private bool _isCompactWindow;
    public bool IsCompactWindow
    {
        get => _isCompactWindow;
        set => SetProperty(ref _isCompactWindow, value);
    }

    private bool _isSidebarRailMode;
    public bool IsSidebarRailMode
    {
        get => _isSidebarRailMode;
        set
        {
            if (SetProperty(ref _isSidebarRailMode, value))
            {
                if (value && IsSearchActive)
                {
                    IsSearchActive = false;
                    SearchQuery = string.Empty;
                }
            }
        }
    }

    private bool _isDiscoveryOpen;
    public bool IsDiscoveryOpen

    {
        get => _isDiscoveryOpen;

        set => SetProperty(ref _isDiscoveryOpen, value);

    }

    private ObservableCollection<ChatItem> _discoveredDevices = new();

    public ObservableCollection<ChatItem> DiscoveredDevices

    {
        get => _discoveredDevices;

        set => SetProperty(ref _discoveredDevices, value);

    }

    private int _selectedProfileTab = 0;

    public int SelectedProfileTab
    {
        get => _selectedProfileTab;
        set
        {
            if (SetProperty(ref _selectedProfileTab, value))
            {
                OnPropertyChanged(nameof(IsMediaTabSelected));
                OnPropertyChanged(nameof(IsFilesTabSelected));
                OnPropertyChanged(nameof(IsGifsTabSelected));
                OnPropertyChanged(nameof(IsAudioTabSelected));
            }
        }
    }

    public bool IsMediaTabSelected => SelectedProfileTab == 0;
    public bool IsFilesTabSelected => SelectedProfileTab == 1;
    public bool IsGifsTabSelected => SelectedProfileTab == 2;
    public bool IsAudioTabSelected => SelectedProfileTab == 3;

    private int _profileGridColumns = 3;
    public int ProfileGridColumns
    {
        get => _profileGridColumns;
        set => SetProperty(ref _profileGridColumns, value);
    }

    public void UpdateDrawerGridColumns(double drawerWidth)
    {
        double contentWidth = drawerWidth - 42.0;
        int cols = 3;
        if (contentWidth >= 480.0)
        {
            cols = 5;
        }
        else if (contentWidth >= 380.0)
        {
            cols = 4;
        }
        else
        {
            cols = 3;
        }

        if (ProfileGridColumns != cols)
        {
            ProfileGridColumns = cols;
        }
    }

    public System.Collections.Generic.IEnumerable<ChatMessage> SharedMedia =>
        SelectedChat?.Messages.Where(m => (m.IsPhoto || m.IsVideo || m.IsVideoNote) && (string.IsNullOrEmpty(m.FilePath) || !m.FilePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))) ?? Enumerable.Empty<ChatMessage>();

    public System.Collections.Generic.IEnumerable<SharedMediaItem> SharedMediaList
    {
        get
        {
            if (SelectedChat == null) yield break;
            foreach (var msg in SelectedChat.Messages)
            {
                if (msg.IsCollage && msg.CollagePaths != null && msg.CollagePaths.Count > 0)
                {
                    foreach (var cp in msg.CollagePaths)
                    {
                        if (File.Exists(cp) && !cp.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                        {
                            yield return new SharedMediaItem
                            {
                                FilePath = cp,
                                IsVideo = false,
                                FormattedTime = msg.FormattedTime,
                                Sender = msg.Sender,
                                SourceMessage = msg
                            };
                        }
                    }
                }
                else if (msg.IsPhoto && !string.IsNullOrEmpty(msg.FilePath) && File.Exists(msg.FilePath) && !msg.FilePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                {
                    yield return new SharedMediaItem
                    {
                        FilePath = msg.FilePath,
                        IsVideo = false,
                        FormattedTime = msg.FormattedTime,
                        Sender = msg.Sender,
                        SourceMessage = msg
                    };
                }
                else if ((msg.IsVideo || msg.IsVideoNote || Views.PhotoViewerWindow.IsVideoPath(msg.FilePath)) && !string.IsNullOrEmpty(msg.FilePath) && File.Exists(msg.FilePath))
                {
                    yield return new SharedMediaItem
                    {
                        FilePath = msg.FilePath,
                        IsVideo = true,
                        DurationText = !string.IsNullOrEmpty(msg.Duration) && msg.Duration != "0:00" ? msg.Duration : "Видео",
                        FormattedTime = msg.FormattedTime,
                        Sender = msg.Sender,
                        SourceMessage = msg
                    };
                }
            }
        }
    }

    public System.Collections.Generic.IEnumerable<ChatMessage> SharedFiles =>
        SelectedChat?.Messages.Where(m => m.IsFile && !m.IsMusic && !m.IsVoice && !m.IsPhoto && !m.IsVideo && !m.IsVideoNote) ?? Enumerable.Empty<ChatMessage>();

    public System.Collections.Generic.IEnumerable<SharedFileItem> SharedFileList
    {
        get
        {
            if (SelectedChat == null) yield break;
            foreach (var msg in SelectedChat.Messages)
            {
                if (msg.IsFile && !msg.IsMusic && !msg.IsVoice && !msg.IsPhoto && !msg.IsVideo && !msg.IsVideoNote && !Views.PhotoViewerWindow.IsVideoPath(msg.FilePath))
                {
                    string fName = msg.FileName ?? (string.IsNullOrEmpty(msg.FilePath) ? "Документ" : Path.GetFileName(msg.FilePath));
                    var (badge, color) = SharedFileItem.GetExtensionStyle(fName);
                    yield return new SharedFileItem
                    {
                        FilePath = msg.FilePath ?? string.Empty,
                        FileName = fName,
                        ExtensionBadge = badge,
                        BadgeBrushHex = color,
                        FormattedSize = msg.FormattedFileSize,
                        FormattedTime = msg.FormattedTime,
                        SourceMessage = msg
                    };
                }
            }
        }
    }

    public System.Collections.Generic.IEnumerable<SharedMediaItem> SharedGifsList
    {
        get
        {
            if (SelectedChat == null) yield break;
            foreach (var msg in SelectedChat.Messages)
            {
                if (!string.IsNullOrEmpty(msg.FilePath) && File.Exists(msg.FilePath) &&
                    (msg.FilePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ||
                     (msg.FileName != null && msg.FileName.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))))
                {
                    yield return new SharedMediaItem
                    {
                        FilePath = msg.FilePath,
                        IsVideo = false,
                        DurationText = "GIF",
                        FormattedTime = msg.FormattedTime,
                        Sender = msg.Sender,
                        SourceMessage = msg
                    };
                }
            }
        }
    }

    public System.Collections.Generic.IEnumerable<ChatMessage> SharedAudio =>
        SelectedChat?.Messages.Where(m => (m.IsVoice || m.IsMusic) && !m.IsPhoto && !m.IsVideo && !m.IsVideoNote) ?? Enumerable.Empty<ChatMessage>();

    public int SharedMediaCount => SharedMediaList.Count();
    public int SharedFilesCount => SharedFileList.Count();
    public int SharedGifsCount => SharedGifsList.Count();
    public int SharedAudioCount => SharedAudio.Count();

    public bool HasSharedMedia => SharedMediaCount > 0;
    public bool HasSharedFiles => SharedFilesCount > 0;
    public bool HasSharedGifs => SharedGifsCount > 0;
    public bool HasSharedAudio => SharedAudioCount > 0;

    public MainViewModel()
    {
        Instance = this;
        _settings.PropertyChanged += async (s, e) =>
        {
            CheckForPendingSettingsChanges();
            try { await _storageService.SaveSettingsAsync(_settings); } catch {}
        };

        _audioService.PlaybackStateChanged += (msg) =>
        {
            RunOnUIThread(() =>
            {
                ActiveAudioMessage = msg;
            });
            if (msg != null)
            {
                SendMyActivityState(msg.IsMusic ? "LISTENING_MUSIC" : "LISTENING_AUDIO");
            }
            else
            {
                SendMyActivityState("IDLE", true);
            }
        };

        ToggleMiniPlayerPlayCommand = new RelayCommand(_ =>
        {
            if (ActiveAudioMessage != null)
            {
                _audioService.TogglePlay(ActiveAudioMessage);
            }
        });

        ToggleChecklistItemCommand = new RelayCommand(async param =>
        {
            if (param is not ChecklistItemModel item || item.ParentMessage == null || SelectedChat == null) return;
            var msg = item.ParentMessage;
            if (!msg.IsFromMe) return;
            string updatedText = msg.ToggleChecklistLine(item.LineIndex);
            msg.Text = updatedText;
            _ = _storageService.SaveChatsAsync(_allChats);

            try
            {
                string targetAddr = !string.IsNullOrWhiteSpace(SelectedChat.DeviceAddress) ? SelectedChat.DeviceAddress : SelectedChat.PeerId;
                byte[] editPayload = PrimePacket.BuildEditMessagePayload(msg.Id, updatedText);
                await SendNetworkPacketAsync(targetAddr, PacketType.Edit, editPayload);
            }
            catch { }
        });

        OpenChecklistDialogCommand = new RelayCommand(_ =>
        {
            if (!HasSelectedChat) return;
            IsAttachmentTrayOpen = false;
            ChecklistDraftTitle = string.Empty;
            ChecklistDraftLines = string.Empty;
            IsChecklistDialogOpen = true;
        });

        CloseChecklistDialogCommand = new RelayCommand(_ =>
        {
            IsChecklistDialogOpen = false;
        });

        SelectAvatarFrameCommand = new RelayCommand(param =>
        {
            if (param is string frameKey && !string.IsNullOrWhiteSpace(frameKey))
            {
                Settings.MyAvatarFrame = frameKey;
                OnPropertyChanged(nameof(Settings));
                DebounceSaveAndBroadcastProfile();
            }
        });

        PickMyCoverCommand = new RelayCommand(async _ =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Выберите обложку профиля",
                Filter = "Изображения|*.jpg;*.jpeg;*.png;*.webp;*.bmp"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                Directory.CreateDirectory(StorageService.MediaDirectory);
                string destPath = Path.Combine(StorageService.MediaDirectory, $"my_cover_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{Path.GetExtension(dlg.FileName)}");
                File.Copy(dlg.FileName, destPath, true);
                Settings.MyCoverPath = destPath;
                await _storageService.SaveSettingsAsync(Settings);
                CaptureSettingsSnapshot();

                byte[] coverBytes = File.ReadAllBytes(destPath);
                foreach (var c in _allChats.Where(c => c.ConnectionState == DeviceConnectionState.Connected))
                {
                    string targetAddr = !string.IsNullOrWhiteSpace(c.DeviceAddress) ? c.DeviceAddress : c.PeerId;
                    _ = SendNetworkPacketAsync(targetAddr, PacketType.Cover, coverBytes);
                }
                StatusMessage = "Обложка профиля обновлена";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Ошибка загрузки обложки: {ex.Message}";
            }
        });

        ClearMyCoverCommand = new RelayCommand(async _ =>
        {
            Settings.MyCoverPath = null;
            await _storageService.SaveSettingsAsync(Settings);
            CaptureSettingsSnapshot();
            foreach (var c in _allChats.Where(c => c.ConnectionState == DeviceConnectionState.Connected))
            {
                string targetAddr = !string.IsNullOrWhiteSpace(c.DeviceAddress) ? c.DeviceAddress : c.PeerId;
                _ = SendNetworkPacketAsync(targetAddr, PacketType.Cover, Array.Empty<byte>());
            }
            StatusMessage = "Обложка профиля удалена";
        });

        SendChecklistCommand = new RelayCommand(async _ =>
        {
            if (SelectedChat == null || string.IsNullOrWhiteSpace(ChecklistDraftLines)) return;
            var lines = ChecklistDraftLines.Replace("\r\n", "\n")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrEmpty(l))
                .Take(30)
                .ToList();
            if (lines.Count == 0) return;

            var sb = new System.Text.StringBuilder();
            if (!string.IsNullOrWhiteSpace(ChecklistDraftTitle))
            {
                sb.AppendLine(ChecklistDraftTitle.Trim());
            }
            for (int i = 0; i < lines.Count; i++)
            {
                sb.Append("- [ ] ").Append(lines[i]);
                if (i < lines.Count - 1) sb.Append('\n');
            }

            IsChecklistDialogOpen = false;
            InputMessageText = sb.ToString();
            await SendTextMessageAsync();
        });

        CloseMiniPlayerCommand = new RelayCommand(_ =>
        {
            _audioService.Stop();
            ActiveAudioMessage = null;
        });

        CycleMiniPlayerSpeedCommand = new RelayCommand(_ =>
        {
            if (ActiveAudioMessage == null) return;
            double next = ActiveAudioMessage.PlaybackSpeed switch
            {
                < 1.25 => 1.5,
                < 1.75 => 2.0,
                _ => 1.0
            };
            _audioService.SetSpeed(ActiveAudioMessage, next);
        });

        SendMessageCommand = new RelayCommand(async () => await SendTextMessageAsync(), () => HasSelectedChat && CanSendMessage);

        ToggleRichFormattingCommand = new RelayCommand(() =>
        {
            IsRichFormattingActive = !IsRichFormattingActive;
        });

        InsertRichFormatCommand = new RelayCommand(paramObj =>
        {
            string param = paramObj as string ?? string.Empty;
            if (string.IsNullOrEmpty(param)) return;
            IsRichFormattingActive = true;
            string cur = InputMessageText ?? string.Empty;
            switch (param.ToUpperInvariant())
            {
                case "B":
                    InputMessageText = string.IsNullOrEmpty(cur) ? "<b>Жирный текст</b>" : $"{cur} <b>жирный</b>";
                    break;
                case "I":
                    InputMessageText = string.IsNullOrEmpty(cur) ? "<i>Курсив</i>" : $"{cur} <i>курсив</i>";
                    break;
                case "H":
                    InputMessageText = string.IsNullOrEmpty(cur) ? "<h3>Заголовок</h3>" : $"{cur}\n<h3>Заголовок</h3>";
                    break;
                case "QUOTE":
                    InputMessageText = string.IsNullOrEmpty(cur) ? "<blockquote>Цитата</blockquote>" : $"{cur}\n<blockquote>Цитата</blockquote>";
                    break;
                case "CODE":
                    InputMessageText = string.IsNullOrEmpty(cur) ? "<code>Код</code>" : $"{cur} <code>код</code>";
                    break;
                case "TABLE":
                    string tableTmpl = "\n<table border=\"1\">\n  <tr><th>Колонка 1</th><th>Колонка 2</th></tr>\n  <tr><td>Ячейка 1</td><td>Ячейка 2</td></tr>\n</table>\n";
                    InputMessageText = cur + tableTmpl;
                    break;
            }
        });

        CancelPendingAttachmentCommand = new RelayCommand(() =>
        {
            PendingAttachment = null;
        });

        AttachFileCommand = new RelayCommand(() =>
        {
            IsAttachmentTrayOpen = false;
            StageAttachment(PacketType.File);
        }, () => HasSelectedChat);

        AttachPhotoCommand = new RelayCommand(() =>
        {
            IsAttachmentTrayOpen = false;
            StageAttachment(PacketType.Photo);
        }, () => HasSelectedChat);

        AttachGifCommand = new RelayCommand(async () =>
        {
            IsAttachmentTrayOpen = false;
            await SendGifAttachmentAsync();
        }, () => HasSelectedChat);

        CancelReplyCommand = new RelayCommand(() => ReplyMessage = null);

        ReplyToMessageCommand = new RelayCommand(param => { if (param is ChatMessage msg) ReplyMessage = msg; });

        CopyMessageCommand = new RelayCommand(param =>

        {
            if (param is ChatMessage msg)

            {
                string textToCopy = !string.IsNullOrEmpty(msg.Text) ? msg.Text :
                                    !string.IsNullOrEmpty(msg.FileName) ? msg.FileName :
                                    msg.FilePath ?? "";

                if (!string.IsNullOrEmpty(textToCopy))
                {
                    Clipboard.SetText(textToCopy);

                    StatusMessage = "Скопировано в буфер обмена";
                }

            }

        });

        DeleteMessageCommand = new RelayCommand(async param =>
        {
            if (param is ChatMessage msg && SelectedChat != null)
            {
                if (!msg.IsFromMe)
                {
                    StatusMessage = "Нельзя удалять сообщения собеседника";
                    return;
                }
                SelectedChat.Messages.Remove(msg);
                if (SelectedChat.PinnedMessageId == msg.Id)
                {
                    SelectedChat.PinnedMessageId = null;
                    SelectedChat.PinnedMessageText = null;
                    SelectedChat.PinnedMessageSender = null;
                }
                if (ReplyMessage?.Id == msg.Id) ReplyMessage = null;
                if (EditingMessage?.Id == msg.Id) EditingMessage = null;

                var lastMsg = SelectedChat.Messages.LastOrDefault();
                SelectedChat.LastMessage = FormatMessageSummary(lastMsg);
                SelectedChat.LastMessageTime = lastMsg?.FormattedTime ?? "";

                byte[] delPayload = System.Text.Encoding.UTF8.GetBytes(msg.Id);
                try
                {
                    string targetAddr = !string.IsNullOrWhiteSpace(SelectedChat.DeviceAddress) ? SelectedChat.DeviceAddress : SelectedChat.PeerId;
                    await SendNetworkPacketAsync(targetAddr, PacketType.DeleteMessage, delPayload);
                }
                catch { }

                await _storageService.SaveChatsAsync(_allChats);
            }
        });

        ScanDevicesCommand = new RelayCommand(async () => await ScanDevicesAsync());

        ConnectChatCommand = new RelayCommand(async () => await ConnectSelectedChatAsync(), () => HasSelectedChat);

        DisconnectChatCommand = new RelayCommand(async () => await DisconnectSelectedChatAsync(), () => HasSelectedChat);
        ToggleReadingModeCommand = new RelayCommand(async () =>
        {
            if (SelectedChat == null) return;
            IsReadingMode = !IsReadingMode;
            if (IsReadingMode)
            {
                SendMyActivityState("READING_MODE", true);
                string addr = !string.IsNullOrWhiteSpace(SelectedChat.DeviceAddress) ? SelectedChat.DeviceAddress : SelectedChat.PeerId;
                await Task.Delay(100);
                await DisconnectDeviceNetworkAsync(addr);
                SelectedChat.IsOnline = false;
                SelectedChat.ConnectionState = DeviceConnectionState.Disconnected;
                StatusMessage = "Режим чтения включен (связь принудительно отключена)";
            }
            else
            {
                SendMyActivityState("IDLE", true);
                await ConnectSelectedChatAsync();
                StatusMessage = $"Подключение к {SelectedChat.DisplayName}...";
            }
        }, () => HasSelectedChat);

        ToggleSettingsCommand = new RelayCommand(() =>
        {
            IsSettingsOpen = !IsSettingsOpen;
            if (IsSettingsOpen) {
                UpdateMediaCacheSize();
                _ = CalculateStorageBreakdownAsync();
                Services.WindowManager.OpenSettings(this);
            } else {
                Services.WindowManager.CloseSettings();
            }
        });

        OpenSearchCommand = new RelayCommand(() => IsSearchActive = true);
        CloseSearchCommand = new RelayCommand(() => IsSearchActive = false);
        ToggleSearchCommand = new RelayCommand(() => IsSearchActive = !IsSearchActive);

        SelectPresetAvatarCommand = new RelayCommand(param =>
        {
            if (param is string assetName && !string.IsNullOrWhiteSpace(assetName))
            {
                try
                {
                    var uri = new Uri($"pack://application:,,,/Assets/{assetName}", UriKind.Absolute);
                    var streamInfo = Application.GetResourceStream(uri);
                    if (streamInfo != null)
                    {
                        using var ms = new MemoryStream();
                        streamInfo.Stream.CopyTo(ms);
                        byte[] bytes = ms.ToArray();
                        string? saved = AvatarManager.SaveAvatarBytesToHistory("my_profile", bytes, ".jpg");
                        if (saved != null)
                        {
                            Settings.MyAvatarPath = null;
                            Settings.MyAvatarPath = saved;
                            OnPropertyChanged(nameof(Settings));
                            _ = _storageService.SaveSettingsAsync(Settings);
                            _ = BroadcastMyProfileAndAvatarAsync();
                            StatusMessage = "Аватар профиля успешно установлен";
                        }
                    }
                }
                catch (Exception ex)
                {
                    StatusMessage = $"Ошибка выбора аватара: {ex.Message}";
                }
            }
        });

        ResetMyAvatarCommand = new RelayCommand(() =>
        {
            AvatarManager.DeleteAvatar("my_profile");
            Settings.MyAvatarPath = null;
            OnPropertyChanged(nameof(Settings));
            _ = _storageService.SaveSettingsAsync(Settings);
            _ = BroadcastMyProfileAndAvatarAsync();
            StatusMessage = "Аватар профиля удален";
        });

        BroadcastProfileCommand = new RelayCommand(async () =>
        {
            await BroadcastMyProfileAndAvatarAsync();
            StatusMessage = "Данные профиля обновлены в сети";
        });

        ClearMediaCacheCommand = new RelayCommand(() =>
        {
            try
            {
                string mediaDir = StorageService.MediaDirectory;
                if (Directory.Exists(mediaDir))
                {
                    foreach (var f in Directory.GetFiles(mediaDir))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
                UpdateMediaCacheSize();
                StatusMessage = "Кэш медиа успешно очищен";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Ошибка очистки кэша: {ex.Message}";
            }
        });

        ClearAllChatsCommand = new RelayCommand(async () =>
        {
            var iconTrash = Application.Current?.TryFindResource("IconTrash") as System.Windows.Media.Geometry;
            bool confirmed = PrimeDesktop.Views.PrimeDialogWindow.Confirm(
                title: "Очистка всех чатов",
                message: "Вы уверены, что хотите удалить все чаты и историю сообщений? Это действие необратимо.",
                positiveText: "Удалить все",
                negativeText: "Отмена",
                isDanger: true,
                icon: iconTrash);

            if (confirmed)
            {
                IsMediaDrawerOpen = false;
                _allChats.Clear();
                ApplySearchFilter();
                SelectedChat = null;
                await _storageService.SaveChatsAsync(_allChats);
                StatusMessage = "Все чаты удалены";
            }
        });

        OpenStorageFolderCommand = new RelayCommand(() =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = StorageService.BaseDirectory,
                    UseShellExecute = true
                });
            }
            catch { }
        });

        ClearBrowserCacheCommand = new RelayCommand(() =>
        {
            try
            {
                string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PrimeBrowserCache");
                if (System.IO.Directory.Exists(tempDir))
                {
                    System.IO.Directory.Delete(tempDir, true);
                }
                PrimeDesktop.Services.BrowserHistoryService.ClearHistory();
            }
            catch { }
            StatusMessage = "Кэш и данные браузера очищены";
        });

        ToggleSelectAllStorageCommand = new RelayCommand(() =>
        {
            bool all = CbStoragePhotos && CbStorageVideos && CbStorageAudio && CbStorageGifs && CbStorageFiles && CbStorageAvatars && CbStorageCache;
            bool targetState = !all;
            CbStoragePhotos = targetState;
            CbStorageVideos = targetState;
            CbStorageAudio = targetState;
            CbStorageGifs = targetState;
            CbStorageFiles = targetState;
            CbStorageAvatars = targetState;
            CbStorageCache = targetState;
        });

        ClearSelectedStorageCommand = new RelayCommand(async () => await ClearSelectedStorageAsync());

        SendHeartCommand = new RelayCommand(() =>
        {
            Settings.ThanksHeartCount++;
            OnPropertyChanged(nameof(ThanksHeartCount));
            _ = _storageService.SaveSettingsAsync(Settings);
            StatusMessage = $"Спасибо за поддержку ({Settings.ThanksHeartCount})";
        });

        OpenGithubCommand = new RelayCommand(() =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://github.com/Vaniahorosh/Prime_messenger_Desktop",
                    UseShellExecute = true
                });
            }
            catch { }
        });

        OpenDevGithubCommand = new RelayCommand(() =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://github.com/Vaniahorosh",
                    UseShellExecute = true
                });
            }
            catch { }
        });

        CheckUpdatesCommand = new RelayCommand(async () => await CheckForUpdatesAsync(silent: false));
        InstallUpdateCommand = new RelayCommand(async () => await DownloadAndApplyUpdateAsync());
        CancelUpdateCommand = new RelayCommand(() => _updateCts?.Cancel());
        DismissUpdateBannerCommand = new RelayCommand(() => IsUpdateBannerDismissed = true);

        ToggleThemeCommand = new RelayCommand(() =>
        {
            string newMode = Settings.DarkTheme ? "light" : "dark";
            ApplyThemeSelection(newMode);
        });

        SetThemeModeCommand = new RelayCommand(param =>
        {
            if (param is string mode && !string.IsNullOrEmpty(mode))
            {
                ApplyThemeSelection(mode);
            }
        });

        ToggleMediaDrawerCommand = new RelayCommand(() => IsMediaDrawerOpen = !IsMediaDrawerOpen);

        ConnectCompanionWifiCommand = new RelayCommand(async () => await ConnectWifiCompanionAsync());

        ChangeContactAvatarCommand = new RelayCommand(() =>
        {
            if (SelectedChat == null) return;

            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Выберите аватар для собеседника",
                Filter = "Изображения (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp|Все файлы (*.*)|*.*"
            };

            if (dlg.ShowDialog() == true)
            {
                string sourceFile = dlg.FileName;
                try
                {
                    var cropper = new Views.AvatarCropperWindow(sourceFile);
                    if (cropper.ShowDialog() == true && !string.IsNullOrEmpty(cropper.CroppedResultPath))
                    {
                        sourceFile = cropper.CroppedResultPath;
                    }
                    else
                    {
                        return;
                    }
                }
                catch { }

                string? saved = AvatarManager.SaveAvatarToHistory(SelectedChat.DeviceAddress, sourceFile);
                if (saved != null)
                {
                    SelectedChat.AddAvatarToHistory(saved);
                    _ = _storageService.SaveChatsAsync(_allChats);
                    StatusMessage = "Аватар добавлен в профиль и историю";
                }
            }
        }, () => HasSelectedChat);

        NextContactAvatarCommand = new RelayCommand(() =>
        {
            SelectedChat?.NextAvatar();
        }, () => SelectedChat != null && SelectedChat.CanGoNextAvatar);

        PrevContactAvatarCommand = new RelayCommand(() =>
        {
            SelectedChat?.PrevAvatar();
        }, () => SelectedChat != null && SelectedChat.CanGoPreviousAvatar);

        DeleteContactAvatarCommand = new RelayCommand(() =>
        {
            if (SelectedChat != null)
            {
                SelectedChat.RemoveCurrentAvatar();
                _ = _storageService.SaveChatsAsync(_allChats);
                StatusMessage = "Аватар удален из истории";
            }
        }, () => SelectedChat != null && SelectedChat.HasAvatar);

        ChangeMyAvatarCommand = new RelayCommand(() =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Выберите свой аватар",
                Filter = "Изображения (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp|Все файлы (*.*)|*.*"
            };

            if (dlg.ShowDialog() == true)
            {
                string sourceFile = dlg.FileName;
                try
                {
                    var cropper = new Views.AvatarCropperWindow(sourceFile);
                    if (cropper.ShowDialog() == true && !string.IsNullOrEmpty(cropper.CroppedResultPath))
                    {
                        sourceFile = cropper.CroppedResultPath;
                    }
                    else
                    {
                        return;
                    }
                }
                catch { }

                string? saved = AvatarManager.SaveAvatar("my_profile", sourceFile);
                if (saved != null)
                {
                    Settings.MyAvatarPath = null;
                    Settings.MyAvatarPath = saved;
                    OnPropertyChanged(nameof(Settings));
                    _ = _storageService.SaveSettingsAsync(Settings);
                    _ = BroadcastMyProfileAndAvatarAsync();
                    StatusMessage = "Аватар профиля успешно обновлен";
                }
            }
        });

        ToggleVoiceRecordCommand = new RelayCommand(async () =>

        {
            if (SelectedChat == null) return;

            if (!_audioService.IsRecording)

            {
                if (_audioService.StartRecording())
                {
                    IsRecordingVoice = true;
                    SendMyActivityState("RECORDING_VOICE", true);
                    SoundEffectService.PlayRecordStart(Settings);
                    StatusMessage = "Запись голосового сообщения...";
                }
            }
            else
            {
                var (path, duration) = _audioService.StopRecording();
                IsRecordingVoice = false;
                SendMyActivityState("IDLE", true);
                SoundEffectService.PlayRecordStop(Settings);
                StatusMessage = "Запись завершена";

                if (!string.IsNullOrEmpty(path))

                {
                    await SendVoiceMessageAsync(path, duration);

                }

            }

        }, () => HasSelectedChat);

        PlayVoiceMessageCommand = new RelayCommand(param =>
        {
            if (param is ChatMessage msg)
            {
                _audioService.TogglePlay(msg);
            }
        });

        SeekVoiceMessageCommand = new RelayCommand(param =>
        {
            if (param is ValueTuple<object, double> (var ctx, var ratio) && ctx is ChatMessage msg)
            {
                _audioService.Seek(msg, ratio);
            }
            else if (param is (ChatMessage m, double r))
            {
                _audioService.Seek(m, r);
            }
        });

        ToggleVoiceSpeedCommand = new RelayCommand(param =>
        {
            if (param is ChatMessage msg)
            {
                double nextSpeed = msg.PlaybackSpeed switch
                {
                    >= 1.95 => 1.0,
                    >= 1.45 => 2.0,
                    _ => 1.5
                };
                _audioService.SetSpeed(msg, nextSpeed);
            }
        });

        TestNotificationSoundCommand = new RelayCommand(() =>
        {
            SoundEffectService.PlayTest(Settings);
        });

        ToggleMuteChatCommand = new RelayCommand(param =>
        {
            if (param is ChatItem chat)
            {
                chat.IsMuted = !chat.IsMuted;
                _ = _storageService.SaveChatsAsync(_allChats);
            }
            else if (SelectedChat != null)
            {
                SelectedChat.IsMuted = !SelectedChat.IsMuted;
                _ = _storageService.SaveChatsAsync(_allChats);
            }
        });

        MarkChatAsReadCommand = new RelayCommand(param =>
        {
            var chat = param as ChatItem ?? SelectedChat;
            if (chat == null || chat.UnreadCount == 0) return;
            chat.UnreadCount = 0;
            _ = _storageService.SaveChatsAsync(_allChats);
            if (IsFilterUnread) ApplySearchFilter();
        });

        SetChatFilterCommand = new RelayCommand(param =>
        {
            if (param is string filter && !string.IsNullOrWhiteSpace(filter))
            {
                ActiveChatFilter = filter;
            }
        });

        TogglePinChatCommand = new RelayCommand(param =>
        {
            var chat = param as ChatItem ?? SelectedChat;
            if (chat == null) return;
            chat.IsPinned = !chat.IsPinned;
            chat.PinnedTimestamp = chat.IsPinned ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : 0;
            ApplySearchFilter();
            _ = _storageService.SaveChatsAsync(_allChats);
            StatusMessage = chat.IsPinned ? $"Чат '{chat.DisplayName}' закреплён" : $"Чат '{chat.DisplayName}' откреплён";
        });

        ToggleArchiveChatCommand = new RelayCommand(param =>
        {
            var chat = param as ChatItem ?? SelectedChat;
            if (chat == null) return;
            chat.IsArchived = !chat.IsArchived;
            if (chat.IsArchived && chat.IsPinned)
            {
                chat.IsPinned = false;
                chat.PinnedTimestamp = 0;
            }
            OnPropertyChanged(nameof(ArchivedChatsCount));
            OnPropertyChanged(nameof(HasArchivedChats));
            if (chat.IsArchived && SelectedChat == chat && !IsFilterArchive)
            {
                SelectedChat = null;
            }
            ApplySearchFilter();
            _ = _storageService.SaveChatsAsync(_allChats);
            StatusMessage = chat.IsArchived ? $"Чат '{chat.DisplayName}' перемещён в архив" : $"Чат '{chat.DisplayName}' возвращён из архива";
        });

        PinMessageCommand = new RelayCommand(param =>
        {
            if (param is not ChatMessage msg || SelectedChat == null) return;
            SelectedChat.PinnedMessageId = msg.Id;
            SelectedChat.PinnedMessageSender = msg.IsFromMe ? Settings.MyDisplayName : SelectedChat.DisplayName;
            string preview = !string.IsNullOrWhiteSpace(msg.Text)
                ? msg.Text
                : (msg.IsVideoNote ? "Видеосообщение" : msg.Type == PacketType.Voice ? "Голосовое сообщение" : msg.HasFileAttachmentCard ? (msg.FileName ?? "Файл") : "Медиавложение");
            SelectedChat.PinnedMessageText = preview.Replace("\r", " ").Replace("\n", " ");
            _ = _storageService.SaveChatsAsync(_allChats);
            StatusMessage = "Сообщение закреплено";
        });

        UnpinMessageCommand = new RelayCommand(_ =>
        {
            if (SelectedChat == null) return;
            SelectedChat.PinnedMessageId = null;
            SelectedChat.PinnedMessageSender = null;
            SelectedChat.PinnedMessageText = null;
            _ = _storageService.SaveChatsAsync(_allChats);
            StatusMessage = "Закреплённое сообщение снято";
        });

        ToggleChatSearchCommand = new RelayCommand(_ =>
        {
            if (SelectedChat == null) return;
            IsChatSearchOpen = !IsChatSearchOpen;
        });

        CloseChatSearchCommand = new RelayCommand(_ =>
        {
            IsChatSearchOpen = false;
        });

        NextChatSearchMatchCommand = new RelayCommand(_ => NavigateChatSearchMatch(1));
        PrevChatSearchMatchCommand = new RelayCommand(_ => NavigateChatSearchMatch(-1));

        CloseForwardDialogCommand = new RelayCommand(_ =>
        {
            IsForwardDialogOpen = false;
            _messageToForward = null;
            ForwardSearchQuery = string.Empty;
        });

        ConfirmForwardToChatCommand = new RelayCommand(param =>
        {
            if (param is not ChatItem targetChat || _messageToForward == null) return;
            var msg = _messageToForward;
            IsForwardDialogOpen = false;
            _messageToForward = null;
            ForwardSearchQuery = string.Empty;

            SelectedChat = targetChat;
            PrepareForwardedMessage(msg);
        });

        ClearChatMessagesCommand = new RelayCommand(async param =>
        {
            var chat = param as ChatItem ?? SelectedChat;
            if (chat != null)
            {
                chat.Messages.Clear();
                chat.PinnedMessageId = null;
                chat.PinnedMessageText = null;
                chat.PinnedMessageSender = null;
                chat.LastMessage = "История сообщений очищена";
                await _storageService.SaveChatsAsync(_allChats);
                StatusMessage = $"История чата '{chat.DisplayName}' очищена";
            }
        });

        CopyChatInfoCommand = new RelayCommand(param =>
        {
            var chat = param as ChatItem ?? SelectedChat;
            if (chat != null)
            {
                string info = chat.DisplayName;
                if (!string.IsNullOrEmpty(info))
                {
                    try
                    {
                        Clipboard.SetText(info);
                        StatusMessage = $"Скопировано в буфер: {info}";
                    }
                    catch { }
                }
            }
        });

        OpenPhotoViewerCommand = new RelayCommand(param =>
        {
            string? path = param as string;
            if (param is CollageItem ci)
            {
                path = ci.FilePath;
            }
            else if (param is ChatMessage msg)
            {
                path = msg.FilePath;
            }
            else if (param is SharedMediaItem smi)
            {
                path = smi.FilePath;
            }
            else if (param is SharedFileItem sfi)
            {
                path = sfi.FilePath;
            }

            if (string.IsNullOrEmpty(path))
            {
                path = SelectedChat?.CurrentAvatarDisplayPath;
            }

            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                ViewedPhotoPath = path;
                IsPhotoViewerOpen = true;

                if (SelectedChat != null && SelectedChat.AvatarHistory != null && SelectedChat.AvatarHistory.Contains(path))
                {
                    var avatarMediaList = SelectedChat.AvatarHistory
                        .Where(File.Exists)
                        .Select(p => new MediaViewerItem
                        {
                            FilePath = p,
                            Sender = SelectedChat.DisplayName,
                            FormattedTime = "История аватарок",
                            IsVideo = false,
                            FileName = Path.GetFileName(p)
                        }).ToList();

                    Services.WindowManager.OpenPhotoViewerWithItems(path, avatarMediaList, this);
                    return;
                }

                Services.WindowManager.OpenPhotoViewer(path, this);
            }
        });

        ViewMyAvatarCommand = new RelayCommand(() =>
        {
            if (!string.IsNullOrEmpty(Settings.MyAvatarPath) && File.Exists(Settings.MyAvatarPath))
            {
                Services.WindowManager.OpenPhotoViewer(Settings.MyAvatarPath, this);
            }
            else
            {
                ChangeMyAvatarCommand.Execute(null);
            }
        });

        ClosePhotoViewerCommand = new RelayCommand(() =>

        {
            IsPhotoViewerOpen = false;

            Services.WindowManager.ClosePhotoViewer();
            ViewedPhotoPath = null;

        });

        OpenKeyMomentsCommand = new RelayCommand(() =>
        {
            if (SelectedChat == null) return;
            KeyMomentsFilter = "all";
            RefreshKeyMoments();
            IsKeyMomentsOpen = true;
        });

        CloseKeyMomentsCommand = new RelayCommand(() => IsKeyMomentsOpen = false);

        SetKeyMomentsFilterCommand = new RelayCommand(param =>
        {
            if (param is string f && !string.IsNullOrWhiteSpace(f))
                KeyMomentsFilter = f;
        });

        JumpToKeyMomentCommand = new RelayCommand(param =>
        {
            if (param is ChatMessage msg)
            {
                IsKeyMomentsOpen = false;
                RequestScrollToMessage?.Invoke(msg.Id);
            }
        });

        OpenFileAttachmentCommand = new RelayCommand(param =>
        {
            string? path = param as string;
            if (param is ChatMessage msg)
            {
                path = msg.FilePath;
            }
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                if (Views.PhotoViewerWindow.IsVideoPath(path) || (param is ChatMessage cm && (cm.IsPhoto || cm.IsVideoNote)))
                {
                    Services.WindowManager.OpenPhotoViewer(path, this);
                    return;
                }

                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = path,
                        UseShellExecute = true
                    });
                }
                catch
                {
                    try
                    {
                        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
                    }
                    catch { }
                }
            }
        });

        SaveViewedPhotoCommand = new RelayCommand(() =>

        {
            if (string.IsNullOrEmpty(ViewedPhotoPath) || !File.Exists(ViewedPhotoPath)) return;

            var dlg = new Microsoft.Win32.SaveFileDialog

            {
                Title = "Сохранить изображение",

                FileName = Path.GetFileName(ViewedPhotoPath),

                Filter = "Изображение PNG (*.png)|*.png|Изображение JPEG (*.jpg)|*.jpg|Все файлы (*.*)|*.*"

            };

            if (dlg.ShowDialog() == true)

            {
                File.Copy(ViewedPhotoPath, dlg.FileName, overwrite: true);

                StatusMessage = "Изображение сохранено";

            }

        });

        CopyViewedPhotoCommand = new RelayCommand(() =>

        {
            if (string.IsNullOrEmpty(ViewedPhotoPath) || !File.Exists(ViewedPhotoPath)) return;

            try

            {
                var bi = new System.Windows.Media.Imaging.BitmapImage(new Uri(ViewedPhotoPath));

                Clipboard.SetImage(bi);

                StatusMessage = "Изображение скопировано в буфер";

            }

            catch { }

        });

        ChangeWallpaperCommand = new RelayCommand(() =>

        {
            var dlg = new Microsoft.Win32.OpenFileDialog

            {
                Title = "Выберите фоновое изображение для чата",

                Filter = "Изображения (*.jpg;*.jpeg;*.png;*.webp)|*.jpg;*.jpeg;*.png;*.webp|Все файлы (*.*)|*.*"

            };

            if (dlg.ShowDialog() == true)

            {
                string wallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrimeDesktop", "Wallpapers");

                Directory.CreateDirectory(wallDir);

                string ext = Path.GetExtension(dlg.FileName);

                string dest = Path.Combine(wallDir, $"chat_wallpaper{ext}");

                File.Copy(dlg.FileName, dest, overwrite: true);

                Settings.ChatWallpaperPath = dest;

                OnPropertyChanged(nameof(Settings));

                _ = _storageService.SaveSettingsAsync(Settings);

                StatusMessage = "Обои чата обновлены";

            }

        });

                CloseActiveChatCommand = new RelayCommand(() =>

        {
            SelectedChat = null;

            IsMediaDrawerOpen = false;

        });

        QuickReactionCommand = new RelayCommand(async param =>

        {
            if (param is ChatMessage msg)

            {
                await SendReactionAsync(msg, "❤️");

            }

        });

        SetReactionCommand = new RelayCommand(async param =>

        {
            if (param is object[] arr && arr.Length >= 2 && arr[0] is ChatMessage m && arr[1] is string r)

            {
                await SendReactionAsync(m, r);

            }

            else if (param is string emoji)

            {
                var target = ContextMenuMessage ?? SelectedChat?.Messages.LastOrDefault();

                if (target != null) await SendReactionAsync(target, emoji);

            }

        });

        ToggleReactionCommand = new RelayCommand(async param =>

        {
            if (param is ChatMessage msg)

            {
                await SendReactionAsync(msg, null);

            }

        });

        OpenDeviceDiscoveryCommand = new RelayCommand(async () =>

        {
            IsDiscoveryOpen = true;

            await ScanDevicesAsync();

        });

        CloseDeviceDiscoveryCommand = new RelayCommand(() =>

        {
            IsDiscoveryOpen = false;

        });

        StartChatWithDiscoveredCommand = new RelayCommand(param =>
        {
            if (param is ChatItem item)
            {
                UnmarkDeviceForgotten(item.DeviceAddress);
                UnmarkDeviceForgotten(item.PeerId);
                _ = _storageService.SaveSettingsAsync(Settings);

                var existing = FindChatByAddressOrPeer(item.PeerId) ?? 
                               FindChatByAddressOrPeer(item.DeviceAddress);

                if (existing == null && !string.IsNullOrWhiteSpace(item.Username) && !IsGenericDeviceName(item.Username))
                {
                    existing = _allChats.FirstOrDefault(c => string.Equals(c.Username, item.Username, StringComparison.OrdinalIgnoreCase));
                }

                if (existing == null)
                {
                    _allChats.Add(item);
                    existing = item;
                    _ = _storageService.SaveChatsAsync(_allChats);
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(item.DeviceAddress) && (string.IsNullOrWhiteSpace(existing.DeviceAddress) || existing.DeviceAddress == existing.PeerId))
                    {
                        existing.DeviceAddress = item.DeviceAddress;
                    }
                    if (!string.IsNullOrWhiteSpace(item.DisplayName) && IsGenericDeviceName(existing.DisplayName))
                    {
                        existing.DisplayName = item.DisplayName;
                    }
                }

                SelectedChat = existing;
                IsDiscoveryOpen = false;
                ApplySearchFilter();
            }
        });

        SelectProfileTabCommand = new RelayCommand(param =>

        {
            if (param is string s && int.TryParse(s, out int tab))

            {
                SelectedProfileTab = tab;

            }

            else if (param is int t)

            {
                SelectedProfileTab = t;

            }

        });

        SelectSettingsTabCommand = new RelayCommand(param =>

        {
            if (param is string s && int.TryParse(s, out int tab)) { SelectedSettingsTab = tab; if (tab == 4) _ = CalculateStorageBreakdownAsync(); }

            else if (param is int t) SelectedSettingsTab = t;

        });

        EditMessageCommand = new RelayCommand(param =>

        {
            if (param is ChatMessage msg && msg.IsFromMe)

            {
                EditingMessage = msg;

                InputMessageText = msg.Text;

            }

        });

        CancelEditCommand = new RelayCommand(() =>

        {
            EditingMessage = null;

            InputMessageText = string.Empty;

        });

        ForwardMessageCommand = new RelayCommand(param =>
        {
            if (param is ChatMessage msg)
            {
                _messageToForward = msg;
                ForwardSearchQuery = string.Empty;
                RefreshForwardCandidateChats();
                IsForwardDialogOpen = true;
            }
        });

        SaveAttachmentCommand = new RelayCommand(param =>
        {
            string? path = null;
            if (param is CollageItem ci) path = ci.FilePath;
            else if (param is ChatMessage msg) path = msg.FilePath;
            else if (param is string s) path = s;

            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            var sfd = new Microsoft.Win32.SaveFileDialog
            {
                FileName = Path.GetFileName(path),
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                Filter = "Все файлы (*.*)|*.*"
            };

            if (sfd.ShowDialog() == true)
            {
                try
                {
                    File.Copy(path, sfd.FileName, true);
                    StatusMessage = $"Файл сохранен: {Path.GetFileName(sfd.FileName)}";
                }
                catch (Exception ex)
                {
                    StatusMessage = $"Ошибка сохранения: {ex.Message}";
                }
            }
        });

        OpenPhotoEditorCommand = new RelayCommand(async param =>

        {
            IsAttachmentTrayOpen = false;
            string? p = param as string;

            if (string.IsNullOrEmpty(p))

            {
                var dlg = new OpenFileDialog

                {
                    Title = "Выберите фото для редактирования",

                    Filter = "Изображения (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp|Все файлы (*.*)|*.*"

                };

                if (dlg.ShowDialog() == true) p = dlg.FileName;

            }

            if (!string.IsNullOrEmpty(p) && File.Exists(p))

            {
                var editor = new Views.PhotoEditorWindow(p);

                if (editor.ShowDialog() == true && !string.IsNullOrEmpty(editor.ResultFilePath))

                {
                    await SendPhotoFileAsync(editor.ResultFilePath);

                }

            }

        });

        OpenFileCommand = new RelayCommand(param =>
        {
            string? p = param as string;
            if (param is SharedFileItem sfi) p = sfi.FilePath;
            else if (param is ChatMessage msg) p = msg.FilePath;

            if (!string.IsNullOrEmpty(p) && File.Exists(p))
            {
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = p,
                        UseShellExecute = true
                    };
                    System.Diagnostics.Process.Start(psi);
                }
                catch { }
            }
        });

        OpenFileLocationCommand = new RelayCommand(param =>
        {
            string? path = param as string;
            if (param is SharedFileItem sfi) path = sfi.FilePath;
            else if (param is ChatMessage msg) path = msg.FilePath;

            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"/select,\"{path}\"",
                        UseShellExecute = true
                    });
                    StatusMessage = $"Файл выделен в проводнике: {Path.GetFileName(path)}";
                    return;
                }

                // If file doesn't exist on disk, open user's Downloads folder
                string downloadsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (!Directory.Exists(downloadsDir))
                {
                    downloadsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrimeDesktop", "Downloads");
                    Directory.CreateDirectory(downloadsDir);
                }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{downloadsDir}\"",
                    UseShellExecute = true
                });
                StatusMessage = "Открыта папка Загрузки";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Не удалось открыть проводник: {ex.Message}";
            }
        });

        ResetAvatarRadiusCommand = new RelayCommand(() =>
        {
            AvatarCornerRadiusPercent = 15;
            OnPropertyChanged(nameof(CanResetAvatarRadius));
        });

        ResetBubbleRadiusCommand = new RelayCommand(() =>
        {
            BubbleRadius = 16;
            OnPropertyChanged(nameof(CanResetBubbleRadius));
        });

        ResetWallpaperOpacityCommand = new RelayCommand(() =>
        {
            Settings.WallpaperOpacity = 0.35;
            OnPropertyChanged(nameof(Settings));
            OnPropertyChanged(nameof(CanResetWallpaperOpacity));
            _ = _storageService.SaveSettingsAsync(Settings);
        });

        ResetVideoNoteRadiusCommand = new RelayCommand(() =>
        {
            VideoNoteRadiusPercent = 50;
            OnPropertyChanged(nameof(CanResetVideoNoteRadius));
        });

        ResetSoundVolumeCommand = new RelayCommand(() =>
        {
            Settings.SoundEffectsVolume = 80;
            OnPropertyChanged(nameof(Settings));
            OnPropertyChanged(nameof(CanResetSoundVolume));
            _ = _storageService.SaveSettingsAsync(Settings);
        });

        ResetAccentColorCommand = new RelayCommand(() =>
        {
            ChangeAccentColorCommand?.Execute("#4D9FFF");
            OnPropertyChanged(nameof(CanResetAccentColor));
        });

        ResetWallpaperCommand = new RelayCommand(() =>

        {
            Settings.ChatWallpaperPath = null;

            OnPropertyChanged(nameof(Settings));

            _ = _storageService.SaveSettingsAsync(Settings);

            StatusMessage = "Обои чата сброшены к стандартным";

        });

        DeleteChatCommand = new RelayCommand(async param =>

        {
            if (param is ChatItem chat)

            {
                await ConfirmAndDeleteChatAsync(chat);

            }

        });

        DeleteSelectedChatCommand = new RelayCommand(async () =>

        {
            if (SelectedChat != null)

            {
                await ConfirmAndDeleteChatAsync(SelectedChat);

            }

        }, () => HasSelectedChat);

        SaveSettingsCommand = new RelayCommand(async () =>
        {
            await ApplyAndSaveSettingsAsync();
        });

        ChangeAccentColorCommand = new RelayCommand(param =>
        {
            if (param is string hex && !string.IsNullOrWhiteSpace(hex))
            {
                hex = hex.Trim();
                if (!hex.StartsWith("#")) hex = "#" + hex;
                ThemeManager.ApplyAccentColor(hex);
                Settings.AccentColorHex = hex;
                _ = _storageService.SaveSettingsAsync(Settings);
                CustomAccentHexInput = hex;
                OnPropertyChanged(nameof(Settings));
                OnPropertyChanged(nameof(CurrentAccentHex));
                OnPropertyChanged(nameof(CanResetAccentColor));
                OnPropertyChanged(nameof(IsWindowsSystemAccentSelected));
            }
        });

        ApplyWindowsAccentColorCommand = new RelayCommand(() =>
        {
            var winHex = ThemeManager.GetWindowsSystemAccentHex();
            WindowsSystemAccentHex = winHex;
            ChangeAccentColorCommand.Execute(winHex);
            StatusMessage = $"Применен системный акцент Windows: {winHex}";
        });

        OpenBrowserCommand = new RelayCommand(param =>
        {
            WindowManager.OpenBrowser(param as string, this);
        });

        ApplyCustomAccentColorCommand = new RelayCommand(() =>
        {
            string hex = CustomAccentHexInput?.Trim() ?? "";
            if (!hex.StartsWith("#")) hex = "#" + hex;
            if (IsCustomAccentHexValid)
            {
                ChangeAccentColorCommand.Execute(hex);
                StatusMessage = $"Акцентный цвет установлен: {hex}";
            }
            else
            {
                StatusMessage = "Некорректный HEX-код цвета. Пример: #4D9FFF";
            }
        });

        PickEyedropperColorCommand = new RelayCommand(() =>
        {
            ScreenColorPicker.StartInteractivePick(hex =>
            {
                RunOnUIThread(() =>
                {
                    CustomAccentHexInput = hex;
                    ChangeAccentColorCommand.Execute(hex);
                    StatusMessage = $"Цвет пипетки применен: {hex}";
                });
            });
        });

        ThemeManager.SystemAccentColorChanged += hex =>
        {
            RunOnUIThread(() =>
            {
                WindowsSystemAccentHex = hex;
                OnPropertyChanged(nameof(IsWindowsSystemAccentSelected));
            });
        };

        // Network wire-up

        _bluetoothService.PacketReceived += OnPacketReceived;
        _bluetoothService.ConnectionStateChanged += OnConnectionStateChanged;
        _bluetoothService.ErrorOccurred += OnNetworkError;
        _bluetoothService.TransferProgressChanged += OnTransferProgressChanged;

        _companionService.PacketReceived += OnPacketReceived;
        _companionService.ConnectionStateChanged += OnConnectionStateChanged;
        _companionService.ErrorOccurred += OnNetworkError;
        _companionService.TransferProgressChanged += OnTransferProgressChanged;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null)
        {
            dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
            {
                _ = InitializeAsync();
            });
        }
        else
        {
            _ = InitializeAsync();
        }

    }

    private static void RunOnUIThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.Invoke(action);
        }
    }

    private async Task InitializeAsync()
    {
        try
        {
            App.Log("[Init] Starting InitializeAsync...");
            Settings = await _storageService.LoadSettingsAsync();

            RunOnUIThread(() =>
            {
                ThemeManager.InitializeTheme(Settings.ThemeMode, Settings.AccentColorHex);
                CustomAccentHexInput = Settings.AccentColorHex;
                InitializeQuickReactions();
            });

            var chats = await _storageService.LoadChatsAsync();
            App.Log($"[Init] Loaded {chats.Count} chats from storage.");

            var cleanChats = await Task.Run(() =>
            {
                var result = new List<ChatItem>();
                foreach (var c in chats)
                {
                    c.DisplayName = PrimeNativeCore.RepairUtf8Mojibake(c.DisplayName);
                    c.LastMessage = PrimeNativeCore.RepairUtf8Mojibake(c.LastMessage);
                    c.Username = PrimeNativeCore.RepairUtf8Mojibake(c.Username);
                    c.Bio = PrimeNativeCore.RepairUtf8Mojibake(c.Bio);
                    if (!string.IsNullOrEmpty(c.PinnedMessageSender))
                        c.PinnedMessageSender = PrimeNativeCore.RepairUtf8Mojibake(c.PinnedMessageSender);
                    if (!string.IsNullOrEmpty(c.PinnedMessageText))
                        c.PinnedMessageText = PrimeNativeCore.RepairUtf8Mojibake(c.PinnedMessageText);

                    if (IsSelfDevice(c.DeviceAddress, c.DisplayName, c.Username) || IsSelfDevice(c.PeerId, c.DisplayName, c.Username))
                    {
                        App.Log($"[Init] Filtering out self chat '{c.DisplayName}' ({c.PeerId}) from loaded storage.");
                        continue;
                    }
                    c.DeduplicateAvatarHistory();
                    ChatMessage? prevMsg = null;
                    for (int mi = 0; mi < c.Messages.Count; mi++)
                    {
                        var m = c.Messages[mi];
                        m.Sender = PrimeNativeCore.RepairUtf8Mojibake(m.Sender);
                        m.Text = PrimeNativeCore.RepairUtf8Mojibake(m.Text);
                        if (!string.IsNullOrEmpty(m.FileName))
                            m.FileName = PrimeNativeCore.RepairUtf8Mojibake(m.FileName);
                        if (!string.IsNullOrEmpty(m.ReplyToSender))
                            m.ReplyToSender = PrimeNativeCore.RepairUtf8Mojibake(m.ReplyToSender);
                        if (!string.IsNullOrEmpty(m.ReplyToText))
                            m.ReplyToText = PrimeNativeCore.RepairUtf8Mojibake(m.ReplyToText);
                        if (mi == 0)
                        {
                            m.ShowDateHeader = true;
                            m.DateHeaderText = ChatMessage.FormatDateHeader(m.DateTimeLocal);
                        }
                        else if (prevMsg != null && prevMsg.DateTimeLocal.Date != m.DateTimeLocal.Date)
                        {
                            m.ShowDateHeader = true;
                            m.DateHeaderText = ChatMessage.FormatDateHeader(m.DateTimeLocal);
                        }
                        else
                        {
                            m.ShowDateHeader = false;
                            m.DateHeaderText = string.Empty;
                        }

                        bool sameGroup = prevMsg != null &&
                                         !m.ShowDateHeader &&
                                         prevMsg.IsFromMe == m.IsFromMe &&
                                         Math.Abs(m.Timestamp - prevMsg.Timestamp) <= 180_000;
                        m.IsGroupedWithPrevious = sameGroup;
                        if (prevMsg != null)
                        {
                            prevMsg.IsGroupedWithNext = sameGroup;
                        }
                        m.IsGroupedWithNext = false;

                        prevMsg = m;

                        if (m.CollagePaths != null && m.CollagePaths.Count > 1 && m.CollageItems.Count == 0)
                        {
                            m.RefreshCollageProperties();
                        }
                        m.RefreshChecklist();
                        m.TryLoadLinkPreview();

                        if (m.IsVideoNote)
                        {
                            string f = (m.FileName ?? m.FilePath ?? "").ToLowerInvariant();
                            bool isRealVn = f.StartsWith("vn_") || f.StartsWith("rec_circle_") || f.StartsWith("rec_videonote_") ||
                                            (m.Text != null && m.Text.StartsWith("VIDEO_NOTE:", StringComparison.OrdinalIgnoreCase));
                            if (!isRealVn)
                            {
                                m.IsVideoNote = false;
                            }
                            else
                            {
                                string shapeTag = "";
                                if (!string.IsNullOrEmpty(m.Text) && m.Text.StartsWith("VIDEO_NOTE:", StringComparison.OrdinalIgnoreCase))
                                {
                                    shapeTag = m.Text.Substring("VIDEO_NOTE:".Length).Trim();
                                }
                                else if (!string.IsNullOrEmpty(m.FileName) && m.FileName.StartsWith("vn_", StringComparison.OrdinalIgnoreCase))
                                {
                                    string withoutExt = Path.GetFileNameWithoutExtension(m.FileName);
                                    var fnParts = withoutExt.Split('_');
                                    if (fnParts.Length >= 3) shapeTag = fnParts[2].Trim();
                                }
                                if (!string.IsNullOrWhiteSpace(shapeTag))
                                {
                                    if (int.TryParse(shapeTag, out int r))
                                        m.VideoNoteRadiusPercent = Math.Clamp(r, 0, 50);
                                    else if (shapeTag.Equals("square", StringComparison.OrdinalIgnoreCase))
                                        m.VideoNoteRadiusPercent = 0;
                                    else if (shapeTag.Equals("circle", StringComparison.OrdinalIgnoreCase))
                                        m.VideoNoteRadiusPercent = 50;
                                    else if (shapeTag.Equals("star", StringComparison.OrdinalIgnoreCase))
                                        m.VideoNoteRadiusPercent = 35;
                                    else if (shapeTag.Equals("prime", StringComparison.OrdinalIgnoreCase))
                                        m.VideoNoteRadiusPercent = 25;
                                }
                            }
                        }
                        m.UpdateReactionGroups(Settings?.MyDisplayName ?? "Я");
                    }

                    if (string.IsNullOrWhiteSpace(c.LastMessage) && c.Messages.Count > 0)
                    {
                        var lastItem = c.Messages[c.Messages.Count - 1];
                        c.LastMessage = FormatMessageSummary(lastItem);
                        c.LastMessageTime = lastItem.FormattedTime;
                    }
                    // Filter out obsolete system chat
                    if (c.PeerId.Equals("peer_prime_support", StringComparison.OrdinalIgnoreCase) ||
                        c.DisplayName.Equals("Команда Прайм", StringComparison.OrdinalIgnoreCase))
                    {
                        App.Log($"[Init] Skipping removed bot chat '{c.DisplayName}' ({c.PeerId})");
                        continue;
                    }

                    // Repair display name if it was accidentally saved as a status message
                    if (IsStatusKeyword(c.DisplayName) ||
                        c.DisplayName == "Ошибка подключения" ||
                        c.DisplayName == "Установка связи...")
                    {
                        c.DisplayName = DeviceAnonymizer.SanitizeDisplayName(null, c.DeviceAddress);
                    }

                    // Anonymize PeerId if it was stored as raw MAC
                    if (DeviceAnonymizer.IsHardwareIdentifier(c.PeerId))
                    {
                        if (string.IsNullOrWhiteSpace(c.DeviceAddress) || c.DeviceAddress == c.PeerId)
                        {
                            c.DeviceAddress = c.PeerId;
                        }
                        c.PeerId = DeviceAnonymizer.GetOpaquePeerId(c.DeviceAddress);
                    }

                    c.DisplayName = DeviceAnonymizer.SanitizeDisplayName(c.DisplayName, c.DeviceAddress);
                    c.Username = DeviceAnonymizer.SanitizeUsername(c.Username, c.DeviceAddress);

                    if (string.IsNullOrEmpty(c.AvatarPath))
                    {
                        c.AvatarPath = AvatarManager.GetAvatarPath(c.DeviceAddress) ?? AvatarManager.GetAvatarPath(c.PeerId);
                    }
                    if (!string.IsNullOrWhiteSpace(c.DeviceAddress) && !string.IsNullOrWhiteSpace(c.PeerId))
                    {
                        _bluetoothService.RegisterPeerAddress(c.PeerId, c.DeviceAddress);
                    }

                    // Deduplicate against already processed chats in result
                    var dup = result.FirstOrDefault(existing =>
                        existing.PeerId.Equals(c.PeerId, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrWhiteSpace(c.DeviceAddress) && !string.IsNullOrWhiteSpace(existing.DeviceAddress) &&
                         BluetoothRfcommService.NormalizeMacAddress(c.DeviceAddress).Equals(BluetoothRfcommService.NormalizeMacAddress(existing.DeviceAddress), StringComparison.OrdinalIgnoreCase)));

                    if (dup != null)
                    {
                        App.Log($"[Init] Merging duplicate saved chat '{c.DisplayName}' into '{dup.DisplayName}'");
                        MergeChats(dup, c);
                    }
                    else
                    {
                        result.Add(c);
                    }
                }
                return result;
            });

            RunOnUIThread(() =>
            {
                var notes = cleanChats.FirstOrDefault(c => c.IsNotesChat);
                if (notes == null)
                {
                    notes = new ChatItem
                    {
                        Id = "local_notes",
                        PeerId = "peer_prime_notes",
                        DeviceAddress = "local_notes",
                        DisplayName = "Заметки",
                        Username = "",
                        Bio = "",
                        IsBluetoothDevice = false,
                        IsPinned = true,
                        IsOnline = false,
                        ConnectionState = DeviceConnectionState.Disconnected,
                        LastMessage = "Локальное хранилище"
                    };
                    _allChats.Add(notes);
                }
                else
                {
                    notes.IsBluetoothDevice = false;
                    notes.IsOnline = false;
                    notes.ConnectionState = DeviceConnectionState.Disconnected;
                    notes.Username = "";
                }

                foreach (var c in cleanChats)
                {
                    _allChats.Add(c);
                }

                // If any corrupt or duplicate chats were filtered/merged, persist cleaned list
                if (_allChats.Count != chats.Count)
                {
                    _ = _storageService.SaveChatsAsync(_allChats);
                }

                ApplySearchFilter();
                // Always start with empty placeholder view as requested
                SelectedChat = null;
            });

            // Start background servers
            _bluetoothService.MyDisplayName = Settings.MyDisplayName;
            _bluetoothService.MyUsername = Settings.MyUsername;
            App.Log($"[Init] Starting Bluetooth RFCOMM server for '{Settings.MyDisplayName}'...");
            await _bluetoothService.StartServerAsync();

            try
            {
                _companionService.MyDisplayName = Settings.MyDisplayName;
                _companionService.MyUsername = Settings.MyUsername;
                App.Log($"[Init] Starting Companion Wi-Fi server...");
                await _companionService.StartServerAsync();
            }
            catch (Exception ex)
            {
                App.Log($"[Init] Companion Wi-Fi server failed to start: {ex.Message}");
            }

            // Automatically discover paired Bluetooth devices and add them to chats if not present (instant, no radio blocking)
            var paired = await _bluetoothService.DiscoverDevicesAsync(includeUnpaired: false);
            App.Log($"[Init] Discovered {paired.Count} paired devices.");
            RunOnUIThread(() =>
            {
                foreach (var dev in paired)
                {
                    // If device is self or was explicitly deleted/forgotten, do not add it
                    if (IsSelfDevice(dev.DeviceAddress, dev.DisplayName, dev.Username) || IsSelfDevice(dev.PeerId, dev.DisplayName, dev.Username))
                    {
                        App.Log($"[Init] Skipping self device '{dev.DisplayName}' ({dev.PeerId} / {dev.DeviceAddress}).");
                        continue;
                    }
                    if (IsDeviceForgotten(dev.DeviceAddress) || IsDeviceForgotten(dev.PeerId))
                    {
                        App.Log($"[Init] Skipping forgotten/deleted device '{dev.DisplayName}' ({dev.PeerId} / {dev.DeviceAddress}).");
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(dev.DeviceAddress) && !string.IsNullOrWhiteSpace(dev.PeerId))
                    {
                        _bluetoothService.RegisterPeerAddress(dev.PeerId, dev.DeviceAddress);
                    }

                    var existing = FindChatByAddressOrPeer(dev.PeerId) ?? 
                                   FindChatByAddressOrPeer(dev.DeviceAddress);

                    if (existing == null && !string.IsNullOrWhiteSpace(dev.Username) && !IsGenericDeviceName(dev.Username))
                    {
                        existing = _allChats.FirstOrDefault(c => string.Equals(c.Username, dev.Username, StringComparison.OrdinalIgnoreCase));
                    }

                    if (existing != null)
                    {
                        if (string.IsNullOrWhiteSpace(existing.DeviceAddress) || existing.DeviceAddress == existing.PeerId)
                        {
                            existing.DeviceAddress = dev.DeviceAddress;
                        }
                        if (!string.IsNullOrWhiteSpace(existing.DeviceAddress) && !string.IsNullOrWhiteSpace(existing.PeerId))
                        {
                            _bluetoothService.RegisterPeerAddress(existing.PeerId, existing.DeviceAddress);
                        }
                        if ((DeviceAnonymizer.IsHardwareIdentifier(existing.DisplayName) || existing.DisplayName.StartsWith("Собеседник")) &&
                            !string.IsNullOrWhiteSpace(dev.DisplayName) && !DeviceAnonymizer.IsHardwareIdentifier(dev.DisplayName))
                        {
                            existing.DisplayName = dev.DisplayName;
                        }
                    }
                    else
                    {
                        _allChats.Add(dev);
                        App.Log($"[Init] Added paired device '{dev.DisplayName}' ({dev.PeerId}) to chat list.");
                        _ = _storageService.SaveChatsAsync(_allChats);
                    }
                }
                ApplySearchFilter();

                // If AutoConnectBluetooth is on, connect to paired devices in background without selecting
                if (Settings.AutoConnectBluetooth)
                {
                    var candidates = _allChats.Where(c => c.IsBluetoothDevice && !c.PeerId.StartsWith("peer_prime")).ToList();
                    foreach (var chat in candidates)
                    {
                        string addr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                        App.Log($"[Init] Auto-connecting to paired device '{chat.DisplayName}' (PeerId={chat.PeerId}, Addr={addr})...");
                        _ = _bluetoothService.ConnectAsync(addr);
                    }
                }
            });

            App.Log("[Init] InitializeAsync completed successfully.");
            _ = Task.Run(async () =>
            {
                await Task.Delay(2500);
                await CheckForUpdatesAsync(silent: true);
            });
        }
        catch (Exception ex)
        {
            App.Log($"[Init FATAL ERROR] InitializeAsync crashed: {ex}");
        }
    }

    private void UpdateChatSearchMatches()
    {
        _chatSearchMatchIds.Clear();
        _chatSearchMatchIndex = -1;

        if (SelectedChat == null || string.IsNullOrWhiteSpace(_chatSearchQuery))
        {
            ChatSearchStatusText = string.Empty;
            return;
        }

        string q = _chatSearchQuery.Trim().ToLowerInvariant();
        foreach (var m in SelectedChat.Messages)
        {
            bool textMatch = !string.IsNullOrEmpty(m.Text) && m.Text.ToLowerInvariant().Contains(q);
            bool fileMatch = !string.IsNullOrEmpty(m.FileName) && m.FileName.ToLowerInvariant().Contains(q);
            if (textMatch || fileMatch)
            {
                _chatSearchMatchIds.Add(m.Id);
            }
        }

        if (_chatSearchMatchIds.Count == 0)
        {
            ChatSearchStatusText = "0 / 0";
            return;
        }

        // Start from the most recent match
        _chatSearchMatchIndex = _chatSearchMatchIds.Count - 1;
        ChatSearchStatusText = $"{_chatSearchMatchIndex + 1} / {_chatSearchMatchIds.Count}";
        ScrollToMessageRequested?.Invoke(_chatSearchMatchIds[_chatSearchMatchIndex]);
    }

    private void NavigateChatSearchMatch(int delta)
    {
        if (_chatSearchMatchIds.Count == 0) return;
        _chatSearchMatchIndex = (_chatSearchMatchIndex + delta + _chatSearchMatchIds.Count) % _chatSearchMatchIds.Count;
        ChatSearchStatusText = $"{_chatSearchMatchIndex + 1} / {_chatSearchMatchIds.Count}";
        ScrollToMessageRequested?.Invoke(_chatSearchMatchIds[_chatSearchMatchIndex]);
    }

    private void RefreshForwardCandidateChats()
    {
        IEnumerable<ChatItem> source = _allChats.Where(c => !c.IsArchived);
        if (!string.IsNullOrWhiteSpace(_forwardSearchQuery))
        {
            string q = _forwardSearchQuery.Trim().ToLowerInvariant();
            source = source.Where(c =>
                c.DisplayName.ToLowerInvariant().Contains(q) ||
                c.Username.ToLowerInvariant().Contains(q));
        }

        ForwardCandidateChats = new ObservableCollection<ChatItem>(
            source.OrderByDescending(c => c.IsPinned).ThenBy(c => c.DisplayName));
    }

    private void PrepareForwardedMessage(ChatMessage msg)
    {
        if (msg.IsCollage && msg.CollagePaths != null && msg.CollagePaths.Count > 1)
        {
            var validCollage = msg.CollagePaths.Where(File.Exists).ToList();
            if (validCollage.Count > 0)
            {
                long totalSize = 0;
                foreach (var fn in validCollage) { try { totalSize += new FileInfo(fn).Length; } catch { } }
                PendingAttachment = new PendingAttachment
                {
                    Type = PacketType.Photo,
                    IsCollage = validCollage.Count > 1,
                    PrimaryFilePath = validCollage[0],
                    FilePaths = validCollage,
                    Title = $"[Переслано] Коллаж ({validCollage.Count})",
                    Subtitle = PendingAttachment.FormatFileSize(totalSize),
                    HasImageThumbnail = true
                };
            }
        }
        else if (!string.IsNullOrEmpty(msg.FilePath) && File.Exists(msg.FilePath))
        {
            long size = 0;
            try { size = new FileInfo(msg.FilePath).Length; } catch { }
            PendingAttachment = new PendingAttachment
            {
                Type = msg.Type,
                IsCollage = false,
                PrimaryFilePath = msg.FilePath,
                FilePaths = new List<string> { msg.FilePath },
                Title = $"[Переслано] {msg.FileName ?? Path.GetFileName(msg.FilePath)}",
                Subtitle = PendingAttachment.FormatFileSize(size),
                HasImageThumbnail = msg.IsPhoto || msg.IsVideo
            };
        }

        if (!string.IsNullOrWhiteSpace(msg.Text))
        {
            InputMessageText = string.IsNullOrEmpty(msg.FilePath) && (msg.CollagePaths == null || msg.CollagePaths.Count == 0)
                ? $"[Переслано от {msg.Sender}]: {msg.Text}"
                : msg.Text;
        }
        StatusMessage = "Сообщение готово к отправке в выбранный чат";
    }

    private void ApplySearchFilter()
    {
        IEnumerable<ChatItem> source = _activeChatFilter switch
        {
            "Archive" => _allChats.Where(c => c.IsArchived),
            "Online" => _allChats.Where(c => !c.IsArchived && (c.IsOnline || c.ConnectionState == DeviceConnectionState.Connected)),
            "Unread" => _allChats.Where(c => !c.IsArchived && c.UnreadCount > 0),
            _ => _allChats.Where(c => !c.IsArchived)
        };

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            var query = SearchQuery.Trim().ToLowerInvariant();
            source = source.Where(c =>
                c.DisplayName.ToLowerInvariant().Contains(query) ||
                c.Username.ToLowerInvariant().Contains(query) ||
                c.LastMessage.ToLowerInvariant().Contains(query) ||
                (c.Messages != null && c.Messages.Any(m => !string.IsNullOrEmpty(m.Text) && m.Text.ToLowerInvariant().Contains(query))));
        }

        var ordered = source
            .OrderByDescending(c => c.IsPinned)
            .ThenByDescending(c => c.IsPinned ? c.PinnedTimestamp : 0)
            .ToList();

        FilteredChats = new ObservableCollection<ChatItem>(ordered);
        OnPropertyChanged(nameof(ArchivedChatsCount));
        OnPropertyChanged(nameof(HasArchivedChats));
        OnPropertyChanged(nameof(TotalUnreadCount));
        OnPropertyChanged(nameof(HasTotalUnread));
        OnPropertyChanged(nameof(WindowTitle));
    }

    public void RecordReactionUsage(string emoji)
    {
        if (string.IsNullOrWhiteSpace(emoji)) return;
        emoji = emoji.Trim();

        var list = Settings.FrequentReactions;
        list.Remove(emoji);
        list.Insert(0, emoji);
        if (list.Count > 30) list = list.Take(30).ToList();
        Settings.FrequentReactions = list;
        _ = _storageService.SaveSettingsAsync(Settings);

        RunOnUIThread(() =>
        {
            _quickReactions.Clear();
            foreach (var r in list) _quickReactions.Add(r);
        });
    }

    private void InitializeQuickReactions()
    {
        var list = Settings.FrequentReactions;
        if (list == null || list.Count == 0)
        {
            list = new List<string> { "👍", "❤️", "🔥", "😂", "🥰", "😮", "😢", "🙏", "👏", "🎉", "💯", "😍", "🤔", "🤝", "🫡", "😎", "🥳", "🚀", "👀" };
            Settings.FrequentReactions = list;
        }
        _quickReactions.Clear();
        foreach (var r in list) _quickReactions.Add(r);
    }

    public async Task SendReactionAsync(ChatMessage message, string? emoji)
    {
        if (SelectedChat == null || message == null) return;

        string myName = !string.IsNullOrWhiteSpace(Settings?.MyDisplayName) ? Settings.MyDisplayName : "Я";
        string? currentMyRx = message.GetMyReaction(myName);

        // Toggle off if clicking the same reaction
        if (!string.IsNullOrEmpty(emoji) && string.Equals(currentMyRx, emoji, StringComparison.OrdinalIgnoreCase))
        {
            emoji = null;
        }

        message.SetUserReaction(myName, emoji, myName);
        _ = _storageService.SaveChatsAsync(_allChats);

        if (!string.IsNullOrWhiteSpace(emoji))
        {
            RecordReactionUsage(emoji);
        }

        byte[] payload = PrimePacket.BuildReactionPayload(message.Id, emoji, myName);
        string targetAddr = !string.IsNullOrWhiteSpace(SelectedChat.DeviceAddress) ? SelectedChat.DeviceAddress : SelectedChat.PeerId;
        try
        {
            await SendNetworkPacketAsync(targetAddr, PacketType.Reaction, payload);
            App.Log($"[Reaction] Sent reaction '{emoji}' for msg '{message.Id}' to '{targetAddr}'");
        }
        catch (Exception ex)
        {
            App.Log($"[Reaction ERROR] Send failed, queuing in outbox: {ex.Message}");
            QueueOutboxPacket(SelectedChat.Id, PacketType.Reaction, payload, message);
        }
    }

public async Task SendTextMessageAsync()
    {
        var targetChat = SelectedChat;
        if (targetChat == null) return;

        if (PendingAttachment != null)
        {
            var pending = PendingAttachment;
            PendingAttachment = null;
            string caption = (InputMessageText ?? "").Trim();
            InputMessageText = string.Empty;
            await SendPendingAttachmentAsync(targetChat, pending, caption);
            return;
        }

        if (string.IsNullOrWhiteSpace(InputMessageText)) return;

        string text = InputMessageText.Trim();
        if (IsRichFormattingActive || text.Contains("<b>") || text.Contains("<i>") || text.Contains("<h3>") || text.Contains("<table>") || text.Contains("<blockquote>"))
        {
            if (!text.StartsWith("[RICH]", StringComparison.OrdinalIgnoreCase))
            {
                text = "[RICH]" + text;
            }
        }
        IsRichFormattingActive = false;

        InputMessageText = string.Empty;

        if (EditingMessage != null)

        {
            var targetMsg = EditingMessage;

            EditingMessage = null;

            targetMsg.Text = text;

            targetMsg.IsEdited = true;

            if (targetMsg == targetChat.Messages.LastOrDefault())
            {
                targetChat.LastMessage = text;
            }

            byte[] editPayload = System.Text.Encoding.UTF8.GetBytes($"{targetMsg.Id}:::{text}");

            try

            {
                string targetAddr = !string.IsNullOrWhiteSpace(targetChat.DeviceAddress) ? targetChat.DeviceAddress : targetChat.PeerId;
                await SendNetworkPacketAsync(targetAddr, PacketType.Edit, editPayload);

            }

            catch { }

            await _storageService.SaveChatsAsync(_allChats);

            return;

        }

        string msgId = Guid.NewGuid().ToString();

        var reply = ReplyMessage;

        ReplyMessage = null;

        var message = new ChatMessage

        {
            Id = msgId,

            Sender = Settings.MyDisplayName,

            Text = text,

            IsFromMe = true,

            FormattedTime = DateTime.Now.ToString("HH:mm"),

            ReplyToId = reply?.Id,

            ReplyToSender = reply?.Sender,

            ReplyToText = !string.IsNullOrWhiteSpace(reply?.Text) ? reply.Text : FormatMessageSummary(reply)

        };

        PrepareMessage(targetChat, message);
        targetChat.Messages.Add(message);
        SoundEffectService.PlaySent(Settings);

        targetChat.LastMessage = text;

        targetChat.LastMessageTime = message.FormattedTime;

        byte[] payload = PrimePacket.BuildTextPayload(

            msgId,

            text,

            reply?.Id,

            reply?.Sender,

            reply?.Text);

        try
        {
            if (targetChat.IsNotesChat)
            {
                message.IsDelivered = true;
                message.IsRead = true;
                await _storageService.SaveChatsAsync(_allChats);
                return;
            }

            string targetAddr = !string.IsNullOrWhiteSpace(targetChat.DeviceAddress) ? targetChat.DeviceAddress : targetChat.PeerId;
            if (!targetChat.IsOnline && !targetChat.PeerId.Equals("peer_prime_support", StringComparison.OrdinalIgnoreCase))
            {
                StatusMessage = $"Подключение к {targetChat.DisplayName}...";
                await ConnectDeviceNetworkAsync(targetAddr);
            }

            await SendNetworkPacketAsync(targetAddr, PacketType.Text, payload);
            message.IsDelivered = true;
        }
        catch (Exception ex)
        {
            App.Log($"[Send] Failed to send message to '{targetChat.DisplayName}', queuing in outbox: {ex.Message}");
            QueueOutboxPacket(targetChat.Id, PacketType.Text, payload, message);
            StatusMessage = "Ожидание соединения для отправки сообщения...";
        }

        await _storageService.SaveChatsAsync(_allChats);

    }

    private async Task SendVoiceMessageAsync(string filePath, string duration)

    {
        var targetChat = SelectedChat;
        if (targetChat == null) return;

        var fileBytes = await File.ReadAllBytesAsync(filePath);

        var reply = ReplyMessage;
        ReplyMessage = null;

        var msg = new ChatMessage
        {
            Sender = Settings.MyDisplayName,
            FilePath = filePath,
            FileName = Path.GetFileName(filePath),
            FileSizeBytes = fileBytes.Length,
            Duration = duration,
            IsFromMe = true,
            Type = PacketType.Voice,
            FormattedTime = DateTime.Now.ToString("HH:mm"),
            ReplyToId = reply?.Id,
            ReplyToSender = reply?.Sender,
            ReplyToText = !string.IsNullOrWhiteSpace(reply?.Text) ? reply.Text : FormatMessageSummary(reply)
        };

        PrepareMessage(targetChat, msg);
        targetChat.Messages.Add(msg);

        targetChat.LastMessage = $"🎤 Голосовое сообщение ({duration})";

        targetChat.LastMessageTime = msg.FormattedTime;

        byte[]? payload = null;
        SendMyActivityState("SENDING_VOICE", true);
        try
        {
            string vFileName = System.IO.Path.GetFileName(filePath);
            payload = PrimePacket.BuildFilePayload(msg.Id, vFileName, fileBytes, duration, isVoice: true);
            string targetAddr = !string.IsNullOrWhiteSpace(targetChat.DeviceAddress) ? targetChat.DeviceAddress : targetChat.PeerId;
            msg.IsTransferring = true;
            msg.TransferProgress = 0;
            DateTime sendStart = DateTime.UtcNow;
            await SendNetworkPacketAsync(targetAddr, PacketType.File, payload, (sent, total) =>
            {
                if (total <= 0) return;
                double pct = Math.Min(99.0, (double)sent / total * 100.0);
                double elapsed = (DateTime.UtcNow - sendStart).TotalSeconds;
                string speed = elapsed > 0.3 ? $"{sent / elapsed / 1024.0:F0} КБ/с" : "";
                RunOnUIThread(() =>
                {
                    msg.TransferProgress = pct;
                    msg.TransferSpeedText = speed;
                    StatusMessage = $"Отправка голосового: {pct:F0}%...";
                });
            });
            RunOnUIThread(() =>
            {
                msg.TransferProgress = 100;
                msg.IsTransferring = false;
                msg.TransferSpeedText = string.Empty;
                msg.IsDelivered = true;
                StatusMessage = "Голосовое сообщение отправлено";
            });
        }
        catch (Exception ex)
        {
            RunOnUIThread(() =>
            {
                msg.IsTransferring = false;
            });
            App.Log($"[Send] Failed to send voice message, queuing in outbox: {ex.Message}");
            if (payload != null) QueueOutboxPacket(targetChat.Id, PacketType.File, payload, msg);
            StatusMessage = "Ожидание соединения для отправки голосового сообщения...";
        }
        finally
        {
            SendMyActivityState("IDLE", true);
        }

        await _storageService.SaveChatsAsync(_allChats);

    }

    public async Task SendPhotoFileAsync(string filePath)

    {
        var targetChat = SelectedChat;
        if (targetChat == null || !File.Exists(filePath)) return;

        string fileName = Path.GetFileName(filePath);

        byte[] fileBytes = await File.ReadAllBytesAsync(filePath);

        var message = new ChatMessage

        {
            Sender = Settings.MyDisplayName,

            Text = fileName,

            FilePath = filePath,

            FileName = fileName,

            FileSizeBytes = fileBytes.Length,

            Type = PacketType.Photo,

            IsFromMe = true,

            FormattedTime = DateTime.Now.ToString("HH:mm")

        };

        PrepareMessage(targetChat, message);
        targetChat.Messages.Add(message);
        SoundEffectService.PlaySent(Settings);

        targetChat.LastMessage = "📷 Фотография";

        targetChat.LastMessageTime = message.FormattedTime;

        SendMyActivityState("SENDING_MEDIA", true);
        try
        {
            string targetAddr = !string.IsNullOrWhiteSpace(targetChat.DeviceAddress) ? targetChat.DeviceAddress : targetChat.PeerId;
            await SendNetworkPacketAsync(targetAddr, PacketType.Photo, fileBytes);
            message.IsDelivered = true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка отправки фото: {ex.Message}";
        }
        finally
        {
            SendMyActivityState("IDLE", true);
        }

        await _storageService.SaveChatsAsync(_allChats);

    }

    public void StageAttachment(PacketType type)
    {
        var targetChat = SelectedChat;
        if (targetChat == null) return;

        SendMyActivityState(type == PacketType.Photo ? "SELECTING_MEDIA" : "SELECTING_FILE", true);

        var dialog = new OpenFileDialog();
        if (type == PacketType.Photo)
        {
            dialog.Title = "Выберите изображение (одно или несколько для коллажа)";
            dialog.Filter = "Изображения|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif|Все файлы|*.*";
            dialog.Multiselect = true;
        }
        else
        {
            dialog.Title = "Выберите файл для отправки";
            dialog.Filter = "Все файлы|*.*";
            dialog.Multiselect = false;
        }

        if (dialog.ShowDialog() != true)
        {
            SendMyActivityState("IDLE", true);
            return;
        }

        StageFilePaths(dialog.FileNames, type);
    }

    public void StageFilePaths(string[] fileNames, PacketType? forcedType = null)
    {
        if (fileNames == null || fileNames.Length == 0) return;

        try
        {
            var validFiles = fileNames.Where(File.Exists).ToArray();
            if (validFiles.Length == 0) return;

            bool isAllMedia = validFiles.All(f =>
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                return ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp" or ".mp4" or ".mov" or ".mkv" or ".webm" or ".avi" or ".3gp";
            });

            bool isPhoto = (forcedType == PacketType.Photo) || isAllMedia;

            if (isPhoto && PendingAttachment != null && PendingAttachment.Type == PacketType.Photo)
            {
                // Combine into collage if an image/collage is already staged
                var combined = new List<string>(PendingAttachment.FilePaths);
                foreach (var vf in validFiles)
                {
                    if (!combined.Contains(vf, StringComparer.OrdinalIgnoreCase))
                    {
                        combined.Add(vf);
                    }
                }

                long totalSize = 0;
                foreach (var fn in combined)
                {
                    try { totalSize += new FileInfo(fn).Length; } catch { }
                }

                string firstExt = Path.GetExtension(combined[0]).ToLowerInvariant();
                bool firstIsImg = firstExt is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp";

                PendingAttachment = new PendingAttachment
                {
                    Type = PacketType.Photo,
                    IsCollage = combined.Count > 1,
                    PrimaryFilePath = combined[0],
                    FilePaths = combined,
                    Title = combined.Count > 1 ? $"Коллаж ({combined.Count} медиа)" : FormatAttachmentTitle(combined[0]),
                    Subtitle = PendingAttachment.FormatFileSize(totalSize),
                    HasImageThumbnail = firstIsImg,
                    Icon = firstIsImg ? "📷" : "🎥"
                };

                StatusMessage = $"Вложение обновлено: {combined.Count} медиа. Добавьте подпись и нажмите Отправить.";
                return;
            }

            if (isPhoto && validFiles.Length > 1)
            {
                // Multi-media collage
                long totalSize = 0;
                foreach (var fn in validFiles)
                {
                    try { totalSize += new FileInfo(fn).Length; } catch { }
                }

                string firstExt = Path.GetExtension(validFiles[0]).ToLowerInvariant();
                bool firstIsImg = firstExt is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp";

                PendingAttachment = new PendingAttachment
                {
                    Type = PacketType.Photo,
                    IsCollage = true,
                    PrimaryFilePath = validFiles[0],
                    FilePaths = validFiles.ToList(),
                    Title = $"Коллаж ({validFiles.Length} медиа)",
                    Subtitle = PendingAttachment.FormatFileSize(totalSize),
                    HasImageThumbnail = firstIsImg,
                    Icon = firstIsImg ? "📷" : "🎥"
                };
            }
            else if (isPhoto)
            {
                // Single photo
                string path = validFiles[0];
                long size = 0;
                try { size = new FileInfo(path).Length; } catch { }

                PendingAttachment = new PendingAttachment
                {
                    Type = PacketType.Photo,
                    IsCollage = false,
                    PrimaryFilePath = path,
                    FilePaths = new List<string> { path },
                    Title = FormatAttachmentTitle(path),
                    Subtitle = PendingAttachment.FormatFileSize(size),
                    HasImageThumbnail = true
                };
            }
            else
            {
                // Document or file
                string path = validFiles[0];
                long size = 0;
                try { size = new FileInfo(path).Length; } catch { }

                PendingAttachment = new PendingAttachment
                {
                    Type = PacketType.File,
                    IsCollage = false,
                    PrimaryFilePath = path,
                    FilePaths = validFiles.ToList(),
                    Title = Path.GetFileName(path),
                    Subtitle = PendingAttachment.FormatFileSize(size),
                    HasImageThumbnail = false,
                    Icon = "📎"
                };
            }

            StatusMessage = "Вложение выбрано. Добавьте подпись и нажмите Отправить.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка подготовки вложения: {ex.Message}";
        }
        finally
        {
            SendMyActivityState("IDLE", true);
        }
    }

    private static string FormatAttachmentTitle(string path)
    {
        string fileName = Path.GetFileName(path);
        if (fileName.StartsWith("Screenshot_", StringComparison.OrdinalIgnoreCase))
        {
            var parts = fileName.Split('_');
            if (parts.Length >= 3 && parts[2].Length >= 6)
            {
                string timeStr = parts[2].Substring(0, 6);
                if (timeStr.Length == 6)
                {
                    return $"Скриншот {timeStr.Substring(0, 2)}:{timeStr.Substring(2, 2)}:{timeStr.Substring(4, 2)}";
                }
            }
            return "Скриншот экрана";
        }
        return fileName;
    }

    public async Task SendPendingAttachmentAsync(ChatItem targetChat, PendingAttachment pending, string caption)
    {
        if (targetChat == null || pending == null) return;

        string? primaryPath = pending.PrimaryFilePath;
        string? lowerPrimary = primaryPath != null ? Path.GetFileName(primaryPath).ToLowerInvariant() : null;
        bool isVidSingle = lowerPrimary != null && (lowerPrimary.EndsWith(".mp4") || lowerPrimary.EndsWith(".mkv") || lowerPrimary.EndsWith(".mov") || lowerPrimary.EndsWith(".avi") || lowerPrimary.EndsWith(".webm"));
        bool isVideoNote = isVidSingle && (lowerPrimary!.StartsWith("vn_") || lowerPrimary.StartsWith("rec_circle_") || lowerPrimary.StartsWith("rec_videonote_"));

        if (isVideoNote)
        {
            SendMyActivityState("SENDING_VIDEO_NOTE", true);
        }
        else if (pending.Type == PacketType.Photo || pending.IsCollage || isVidSingle)
        {
            SendMyActivityState("SENDING_MEDIA", true);
        }
        else
        {
            SendMyActivityState("SENDING_FILE", true);
        }

        string targetAddr = !string.IsNullOrWhiteSpace(targetChat.DeviceAddress) ? targetChat.DeviceAddress : targetChat.PeerId;

        // Auto-connect if disconnected
        if (!targetChat.IsOnline && !targetChat.PeerId.Equals("peer_prime_support", StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = $"Подключение к {targetChat.DisplayName}...";
            await ConnectDeviceNetworkAsync(targetAddr);
        }

        try
        {
            var reply = ReplyMessage;
            ReplyMessage = null;

            if (pending.IsCollage && pending.FilePaths.Count > 1)
            {
                // Process each collage item
                var items = new List<(byte[] data, string ext, bool isVideo)>();
                var collagePaths = new List<string>();

                foreach (var fn in pending.FilePaths)
                {
                    if (!File.Exists(fn)) continue;
                    string ext = Path.GetExtension(fn).TrimStart('.').ToLowerInvariant();
                    bool isVid = ext is "mp4" or "mov" or "mkv" or "webm" or "avi" or "3gp";
                    byte[] data = isVid 
                        ? await File.ReadAllBytesAsync(fn) 
                        : await ImageProcessingService.OptimizeImageForTransferAsync(fn, 2048, 82);
                    items.Add((data, string.IsNullOrEmpty(ext) ? "jpg" : ext, isVid));
                    collagePaths.Add(fn);
                }

                if (items.Count == 0) return;

                var message = new ChatMessage
                {
                    Sender = Settings.MyDisplayName,
                    Text = caption,
                    FilePath = collagePaths.FirstOrDefault(),
                    Type = PacketType.Photo,
                    IsFromMe = true,
                    FormattedTime = DateTime.Now.ToString("HH:mm"),
                    ReplyToId = reply?.Id,
                    ReplyToSender = reply?.Sender,
                    ReplyToText = !string.IsNullOrWhiteSpace(reply?.Text) ? reply.Text : FormatMessageSummary(reply)
                };
                message.SetCollagePaths(collagePaths);

                PrepareMessage(targetChat, message);
                targetChat.Messages.Add(message);
                SoundEffectService.PlaySent(Settings);
                targetChat.LastMessage = !string.IsNullOrWhiteSpace(caption) ? $"📷 {caption}" : "📷 Коллаж";
                targetChat.LastMessageTime = message.FormattedTime;

                byte[]? payload = null;
                try
                {
                    payload = PrimePacket.BuildCollagePayload(message.Id, items, caption);
                    message.IsTransferring = true;
                    message.TransferProgress = 0;
                    DateTime sendStart = DateTime.UtcNow;
                    await SendNetworkPacketAsync(targetAddr, PacketType.Photo, payload, (sent, total) =>
                    {
                        if (total <= 0) return;
                        double pct = Math.Min(99.0, (double)sent / total * 100.0);
                        double elapsed = (DateTime.UtcNow - sendStart).TotalSeconds;
                        string speed = elapsed > 0.3 ? $"{sent / elapsed / 1024.0:F0} КБ/с" : "";
                        RunOnUIThread(() =>
                        {
                            message.TransferProgress = pct;
                            message.TransferSpeedText = speed;
                            StatusMessage = $"Отправка коллажа: {pct:F0}% ({sent / 1024} / {total / 1024} КБ{(!string.IsNullOrEmpty(speed) ? $", {speed}" : "")})...";
                        });
                    });
                    RunOnUIThread(() =>
                    {
                        message.TransferProgress = 100;
                        message.IsTransferring = false;
                        message.TransferSpeedText = string.Empty;
                        message.IsDelivered = true;
                        StatusMessage = "Коллаж отправлен";
                    });
                }
                catch (Exception ex)
                {
                    RunOnUIThread(() =>
                    {
                        message.IsTransferring = false;
                    });
                    App.Log($"[Send] Failed to send collage, queuing in outbox: {ex.Message}");
                    if (payload != null) QueueOutboxPacket(targetChat.Id, PacketType.Photo, payload, message);
                    StatusMessage = "Ожидание соединения для отправки коллажа...";
                }
            }
            else if (pending.Type == PacketType.Photo)
            {
                // Single photo with optional caption
                string? filePath = pending.PrimaryFilePath;
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;

                byte[] optimizedBytes = await ImageProcessingService.OptimizeImageForTransferAsync(filePath, 2048, 85);
                string fileName = Path.GetFileName(filePath) ?? "photo.jpg";

                var singleMsg = new ChatMessage
                {
                    Sender = Settings.MyDisplayName,
                    Text = caption,
                    FilePath = filePath,
                    FileName = fileName,
                    FileSizeBytes = optimizedBytes.Length,
                    Type = PacketType.Photo,
                    IsFromMe = true,
                    FormattedTime = DateTime.Now.ToString("HH:mm"),
                    ReplyToId = reply?.Id,
                    ReplyToSender = reply?.Sender,
                    ReplyToText = !string.IsNullOrWhiteSpace(reply?.Text) ? reply.Text : FormatMessageSummary(reply)
                };

                PrepareMessage(targetChat, singleMsg);
                targetChat.Messages.Add(singleMsg);
                SoundEffectService.PlaySent(Settings);
                targetChat.LastMessage = !string.IsNullOrWhiteSpace(caption) ? $"📷 {caption}" : "📷 Фотография";
                targetChat.LastMessageTime = singleMsg.FormattedTime;

                byte[]? payload = null;
                try
                {
                    payload = PrimePacket.BuildPhotoPayload(singleMsg.Id, optimizedBytes, caption);
                    singleMsg.IsTransferring = true;
                    singleMsg.TransferProgress = 0;
                    DateTime sendStart = DateTime.UtcNow;
                    await SendNetworkPacketAsync(targetAddr, PacketType.Photo, payload, (sent, total) =>
                    {
                        if (total <= 0) return;
                        double pct = Math.Min(99.0, (double)sent / total * 100.0);
                        double elapsed = (DateTime.UtcNow - sendStart).TotalSeconds;
                        string speed = elapsed > 0.3 ? $"{sent / elapsed / 1024.0:F0} КБ/с" : "";
                        RunOnUIThread(() =>
                        {
                            singleMsg.TransferProgress = pct;
                            singleMsg.TransferSpeedText = speed;
                            StatusMessage = $"Отправка фото: {pct:F0}% ({sent / 1024} / {total / 1024} КБ{(!string.IsNullOrEmpty(speed) ? $", {speed}" : "")})...";
                        });
                    });
                    RunOnUIThread(() =>
                    {
                        singleMsg.TransferProgress = 100;
                        singleMsg.IsTransferring = false;
                        singleMsg.TransferSpeedText = string.Empty;
                        singleMsg.IsDelivered = true;
                        StatusMessage = "Фотография отправлена";
                    });
                }
                catch (Exception ex)
                {
                    RunOnUIThread(() =>
                    {
                        singleMsg.IsTransferring = false;
                    });
                    App.Log($"[Send] Failed to send photo, queuing in outbox: {ex.Message}");
                    if (payload != null) QueueOutboxPacket(targetChat.Id, PacketType.Photo, payload, singleMsg);
                    StatusMessage = "Ожидание соединения для отправки фото...";
                }
            }
            else
            {
                // Document or file with optional caption
                string? filePath = pending.PrimaryFilePath;
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;

                string fileName = Path.GetFileName(filePath) ?? "file";
                byte[] fileBytes = await File.ReadAllBytesAsync(filePath);

                string lowerSingle = fileName.ToLowerInvariant();
                isVidSingle = lowerSingle.EndsWith(".mp4") || lowerSingle.EndsWith(".mkv") || lowerSingle.EndsWith(".mov") || lowerSingle.EndsWith(".avi") || lowerSingle.EndsWith(".webm");
                isVideoNote = isVidSingle && (lowerSingle.StartsWith("vn_") || lowerSingle.StartsWith("rec_circle_") || lowerSingle.StartsWith("rec_videonote_"));

                var singleMsg = new ChatMessage
                {
                    Sender = Settings.MyDisplayName,
                    Text = caption,
                    FilePath = filePath,
                    FileName = fileName,
                    FileSizeBytes = fileBytes.Length,
                    Type = PacketType.File,
                    IsVideoNote = isVideoNote,
                    VideoNoteRadiusPercent = Settings.VideoNoteRadiusPercent,
                    IsFromMe = true,
                    FormattedTime = DateTime.Now.ToString("HH:mm"),
                    ReplyToId = reply?.Id,
                    ReplyToSender = reply?.Sender,
                    ReplyToText = !string.IsNullOrWhiteSpace(reply?.Text) ? reply.Text : FormatMessageSummary(reply)
                };

                PrepareMessage(targetChat, singleMsg);
                targetChat.Messages.Add(singleMsg);
                SoundEffectService.PlaySent(Settings);
                if (!string.IsNullOrWhiteSpace(caption)) targetChat.LastMessage = $"📎 {caption}";
                else if (isVideoNote) targetChat.LastMessage = "📹 Видеосообщение";
                else if (isVidSingle) targetChat.LastMessage = $"🎥 {fileName}";
                else targetChat.LastMessage = $"📎 {fileName}";
                targetChat.LastMessageTime = singleMsg.FormattedTime;

                byte[]? payload = null;
                try
                {
                    string effectiveCaption = isVideoNote ? $"VIDEO_NOTE:{Settings.VideoNoteRadiusPercent}" : caption;
                    payload = PrimePacket.BuildFilePayload(singleMsg.Id, fileName, fileBytes, "00:00", false, effectiveCaption);
                    singleMsg.IsTransferring = true;
                    singleMsg.TransferProgress = 0;
                    DateTime sendStart = DateTime.UtcNow;
                    string label = isVideoNote ? "видеосообщения" : (isVidSingle ? "видео" : "файла");
                    await SendNetworkPacketAsync(targetAddr, PacketType.File, payload, (sent, total) =>
                    {
                        if (total <= 0) return;
                        double pct = Math.Min(99.0, (double)sent / total * 100.0);
                        double elapsed = (DateTime.UtcNow - sendStart).TotalSeconds;
                        string speed = elapsed > 0.3 ? $"{sent / elapsed / 1024.0:F0} КБ/с" : "";
                        RunOnUIThread(() =>
                        {
                            singleMsg.TransferProgress = pct;
                            singleMsg.TransferSpeedText = speed;
                            StatusMessage = $"Отправка {label}: {pct:F0}% ({sent / 1024} / {total / 1024} КБ{(!string.IsNullOrEmpty(speed) ? $", {speed}" : "")})...";
                        });
                    });
                    RunOnUIThread(() =>
                    {
                        singleMsg.TransferProgress = 100;
                        singleMsg.IsTransferring = false;
                        singleMsg.TransferSpeedText = string.Empty;
                        singleMsg.IsDelivered = true;
                        StatusMessage = $"{char.ToUpper(label[0]) + label.Substring(1)} отправлено";
                    });
                }
                catch (Exception ex)
                {
                    RunOnUIThread(() =>
                    {
                        singleMsg.IsTransferring = false;
                    });
                    App.Log($"[Send] Failed to send attachment, queuing in outbox: {ex.Message}");
                    if (payload != null) QueueOutboxPacket(targetChat.Id, PacketType.File, payload, singleMsg);
                    StatusMessage = "Ожидание соединения для отправки файла...";
                }
            }

            await _storageService.SaveChatsAsync(_allChats);
        }
        finally
        {
            SendMyActivityState("IDLE", true);
        }
    }

    public Task SendAttachmentAsync(PacketType type)
    {
        StageAttachment(type);
        return Task.CompletedTask;
    }

    public async Task SendGifAttachmentAsync()
    {
        var targetChat = SelectedChat;
        if (targetChat == null) return;

        SendMyActivityState("SELECTING_MEDIA", true);

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Выберите GIF-анимацию",
            Filter = "GIF-анимация (*.gif)|*.gif|Все файлы (*.*)|*.*",
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
        {
            SendMyActivityState("IDLE", true);
            return;
        }

        SendMyActivityState("SENDING_PHOTO", true);

        string targetAddr = !string.IsNullOrWhiteSpace(targetChat.DeviceAddress) ? targetChat.DeviceAddress : targetChat.PeerId;
        if (!targetChat.IsOnline && !targetChat.PeerId.Equals("peer_prime_support", StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = $"Подключение к {targetChat.DisplayName}...";
            await ConnectDeviceNetworkAsync(targetAddr);
        }

        string filePath = dialog.FileName;
        string fileName = System.IO.Path.GetFileName(filePath);
        byte[] fileBytes = await System.IO.File.ReadAllBytesAsync(filePath);

        var singleMsg = new ChatMessage
        {
            Sender = Settings.MyDisplayName,
            Text = fileName,
            FilePath = filePath,
            FileName = fileName,
            FileSizeBytes = fileBytes.Length,
            Type = PacketType.Photo,
            IsFromMe = true,
            FormattedTime = DateTime.Now.ToString("HH:mm")
        };

        PrepareMessage(targetChat, singleMsg);
        targetChat.Messages.Add(singleMsg);
        targetChat.LastMessage = "👾 GIF-анимация";
        targetChat.LastMessageTime = singleMsg.FormattedTime;

        try
        {
            byte[] payload = PrimePacket.BuildPhotoPayload(singleMsg.Id, fileBytes, "");
            await SendNetworkPacketAsync(targetAddr, PacketType.Photo, payload);
            singleMsg.IsDelivered = true;
        }
        catch (Exception ex)
        {
            App.Log($"[Attachment] Failed to send GIF: {ex.Message}");
            singleMsg.IsDelivered = false;
            StatusMessage = "Ошибка отправки GIF-анимации";
        }
        finally
        {
            SendMyActivityState("IDLE", true);
        }

        _ = _storageService.SaveChatsAsync(_allChats);
    }

    private DateTime _lastTypingSentTime = DateTime.MinValue;

    public void SendMyActivityState(string state, bool force = false)
    {
        if (SelectedChat == null) return;
        state = string.IsNullOrWhiteSpace(state) ? "IDLE" : state.Trim();

        if (!force && state == _myCurrentActivityState && (DateTime.UtcNow - _lastActivitySentTime).TotalSeconds < 2.5)
        {
            return;
        }

        _myCurrentActivityState = state;
        _lastActivitySentTime = DateTime.UtcNow;

        string targetAddr = !string.IsNullOrWhiteSpace(SelectedChat.DeviceAddress) ? SelectedChat.DeviceAddress : SelectedChat.PeerId;
        if (!string.IsNullOrWhiteSpace(targetAddr))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    byte[] payload = PrimePacket.BuildTypingPayload($"STATE:{state}");
                    await SendNetworkPacketAsync(targetAddr, PacketType.Typing, payload);
                }
                catch { }
            });
        }

        RunOnUIThread(() =>
        {
            _myActivityIdleTimer?.Stop();
            if (state != "IDLE")
            {
                double timeoutSeconds = 4.5;
                var upper = state.ToUpperInvariant();
                if (upper.StartsWith("RECORDING") || upper.StartsWith("SENDING")) timeoutSeconds = 12.0;
                else if (upper.StartsWith("SELECTING") || upper.StartsWith("VIEWING") || upper.StartsWith("LISTENING")) timeoutSeconds = 7.0;

                _myActivityIdleTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(timeoutSeconds) };
                _myActivityIdleTimer.Tick += (s, e) =>
                {
                    _myActivityIdleTimer.Stop();
                    if (_myCurrentActivityState == state)
                    {
                        SendMyActivityState("IDLE", true);
                    }
                };
                _myActivityIdleTimer.Start();
            }
        });
    }

    private void NotifyTyping()
    {
        SendMyActivityState("TYPING");
    }

    public async Task ScanDevicesAsync()
    {
        IsScanning = true;
        StatusMessage = "Поиск собеседников (Bluetooth и Wi-Fi)...";

        try
        {
            DiscoveredDevices.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Wi-Fi discovery
            try
            {
                var wifiFound = await _companionService.DiscoverDevicesAsync();
                foreach (var dev in wifiFound)
                {
                    string key = !string.IsNullOrWhiteSpace(dev.DeviceAddress) ? dev.DeviceAddress : dev.PeerId;
                    if (seen.Add(key))
                    {
                        DiscoveredDevices.Add(dev);
                    }
                }
            }
            catch (Exception ex)
            {
                App.Log($"[Scan] Wi-Fi discover error: {ex.Message}");
            }

            // 2. Bluetooth discovery
            try
            {
                var btFound = await _bluetoothService.DiscoverDevicesAsync();
                foreach (var dev in btFound)
                {
                    string key = !string.IsNullOrWhiteSpace(dev.DeviceAddress) ? dev.DeviceAddress : dev.PeerId;
                    if (seen.Add(key))
                    {
                        DiscoveredDevices.Add(dev);
                    }
                }
            }
            catch (Exception ex)
            {
                App.Log($"[Scan] Bluetooth discover error: {ex.Message}");
            }

            StatusMessage = $"Поиск завершен. Найдено устройств: {DiscoveredDevices.Count}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Scan error: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    public async Task ConnectSelectedChatAsync()
    {
        if (SelectedChat == null) return;

        StatusMessage = $"Подключение к {SelectedChat.DisplayName}...";
        string addr = !string.IsNullOrWhiteSpace(SelectedChat.DeviceAddress) ? SelectedChat.DeviceAddress : SelectedChat.PeerId;
        await ConnectDeviceNetworkAsync(addr);
    }

    public async Task DisconnectSelectedChatAsync()
    {
        if (SelectedChat == null) return;

        string addr = !string.IsNullOrWhiteSpace(SelectedChat.DeviceAddress) ? SelectedChat.DeviceAddress : SelectedChat.PeerId;
        await DisconnectDeviceNetworkAsync(addr);
    }

    public bool IsSelfDevice(string? addrOrPeer, string? displayName = null, string? username = null)
    {
        try
        {
            // 1. Check against local username (unique identifier)
            if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(Settings.MyUsername))
            {
                if (string.Equals(username.Trim(), Settings.MyUsername.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            // Also check if both username and displayName match and are non-generic
            if (!string.IsNullOrWhiteSpace(displayName) && !string.IsNullOrWhiteSpace(username) &&
                !string.IsNullOrWhiteSpace(Settings.MyDisplayName) && !string.IsNullOrWhiteSpace(Settings.MyUsername))
            {
                if (string.Equals(displayName.Trim(), Settings.MyDisplayName.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(username.Trim(), Settings.MyUsername.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            // 2. Check MAC addresses of all local network / bluetooth adapters
            if (!string.IsNullOrWhiteSpace(addrOrPeer))
            {
                string norm = BluetoothRfcommService.NormalizeMacAddress(addrOrPeer);
                if (!string.IsNullOrWhiteSpace(norm))
                {
                    foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        var bytes = nic.GetPhysicalAddress().GetAddressBytes();
                        if (bytes != null && bytes.Length == 6)
                        {
                            string nicMac = string.Join(":", bytes.Select(b => b.ToString("X2")));
                            if (string.Equals(norm, nicMac, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }
                }
            }
        }
        catch { }

        return false;
    }

    public bool IsDeviceForgotten(string? addrOrPeer)
    {
        if (string.IsNullOrWhiteSpace(addrOrPeer)) return false;
        var norm = addrOrPeer.Trim().ToUpperInvariant();
        var hw = _bluetoothService.ResolveHardwareAddress(norm);
        var normHw = !string.IsNullOrWhiteSpace(hw) ? BluetoothRfcommService.NormalizeMacAddress(hw) : string.Empty;

        lock (Settings.ForgottenDevices)
        {
            return Settings.ForgottenDevices.Any(f =>
            {
                var fNorm = f.Trim().ToUpperInvariant();
                if (fNorm == norm) return true;
                if (!string.IsNullOrEmpty(normHw) && BluetoothRfcommService.NormalizeMacAddress(fNorm) == normHw) return true;
                return false;
            });
        }
    }

    public void MarkDeviceForgotten(string? addrOrPeer)
    {
        if (string.IsNullOrWhiteSpace(addrOrPeer)) return;
        var norm = addrOrPeer.Trim().ToUpperInvariant();
        lock (Settings.ForgottenDevices)
        {
            if (!Settings.ForgottenDevices.Contains(norm))
            {
                Settings.ForgottenDevices.Add(norm);
            }
            var hw = _bluetoothService.ResolveHardwareAddress(norm);
            if (!string.IsNullOrWhiteSpace(hw))
            {
                var normHw = BluetoothRfcommService.NormalizeMacAddress(hw);
                if (!string.IsNullOrWhiteSpace(normHw) && !Settings.ForgottenDevices.Contains(normHw))
                {
                    Settings.ForgottenDevices.Add(normHw);
                }
            }
        }
    }

    public void UnmarkDeviceForgotten(string? addrOrPeer)
    {
        if (string.IsNullOrWhiteSpace(addrOrPeer)) return;
        var norm = addrOrPeer.Trim().ToUpperInvariant();
        var hw = _bluetoothService.ResolveHardwareAddress(norm);
        var normHw = !string.IsNullOrWhiteSpace(hw) ? BluetoothRfcommService.NormalizeMacAddress(hw) : string.Empty;

        lock (Settings.ForgottenDevices)
        {
            Settings.ForgottenDevices.RemoveAll(f =>
            {
                var fNorm = f.Trim().ToUpperInvariant();
                if (fNorm == norm) return true;
                if (!string.IsNullOrEmpty(normHw) && BluetoothRfcommService.NormalizeMacAddress(fNorm) == normHw) return true;
                return false;
            });
        }
    }

    public async Task ConnectWifiCompanionAsync()
    {
        try
        {
            StatusMessage = "Поиск смартфона по Wi-Fi...";
            var devices = await _companionService.DiscoverDevicesAsync();
            if (devices.Count > 0)
            {
                var target = devices[0];
                StatusMessage = $"Подключение к {target.DisplayName} по Wi-Fi...";
                bool connected = await _companionService.ConnectAsync(target.DeviceAddress);
                if (connected)
                {
                    StatusMessage = $"Синхронизация по Wi-Fi активна: {target.DisplayName}";
                    return;
                }
            }
            StatusMessage = "Смартфон в сети Wi-Fi не найден. Убедитесь, что Prime запущен на телефоне.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка подключения Wi-Fi: {ex.Message}";
        }
    }

    private async Task ConfirmAndDeleteChatAsync(ChatItem chat)
    {
        var iconTrash = Application.Current?.TryFindResource("IconTrash") as System.Windows.Media.Geometry;
        bool confirmed = PrimeDesktop.Views.PrimeDialogWindow.Confirm(
            title: "Удалить чат?",
            message: $"Вы действительно хотите удалить переписку и контакт «{chat.DisplayName}»?\n\nДиалог будет навсегда удален из списка чатов, а устройство полностью забыто.",
            positiveText: "Удалить",
            negativeText: "Отмена",
            isDanger: true,
            icon: iconTrash);

        if (!confirmed) return;

        string targetAddr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;

        // Remember as forgotten in persistent settings
        MarkDeviceForgotten(chat.DeviceAddress);
        MarkDeviceForgotten(chat.PeerId);
        _ = _storageService.SaveSettingsAsync(Settings);

        byte[] payload = System.Text.Encoding.UTF8.GetBytes($"DELETE_CHAT:name={Settings.MyDisplayName};login={Settings.MyUsername};");

        try
        {
            if (!string.IsNullOrWhiteSpace(targetAddr))
            {
                if (!_bluetoothService.IsConnected(targetAddr) && !_companionService.IsConnected(targetAddr))
                {
                    // Attempt quick connect to deliver deletion packet
                    try
                    {
                        using var cts = new CancellationTokenSource(1500);
                        await _bluetoothService.ConnectAsync(targetAddr);
                    }
                    catch { }
                }

                if (_companionService.IsConnected(targetAddr))
                {
                    await _companionService.SendPacketAsync(targetAddr, PacketType.ChatDeleted, payload);
                    await Task.Delay(100);
                }
                else if (_bluetoothService.IsConnected(targetAddr))
                {
                    await _bluetoothService.SendPacketAsync(targetAddr, PacketType.ChatDeleted, payload);
                    await Task.Delay(100);
                }
            }
        }
        catch { }

        try
        {
            if (!string.IsNullOrWhiteSpace(targetAddr))
            {
                await _bluetoothService.DisconnectAsync(targetAddr);
                await _companionService.DisconnectAsync(targetAddr);
            }
        }
        catch { }

        // Forget device completely
        _bluetoothService.ForgetDevice(chat.DeviceAddress);
        _bluetoothService.ForgetDevice(chat.PeerId);
        _companionService.ForgetDevice(chat.DeviceAddress);
        _companionService.ForgetDevice(chat.PeerId);

        var discovered = DiscoveredDevices.FirstOrDefault(d => d.PeerId == chat.PeerId || d.DeviceAddress == chat.DeviceAddress);
        if (discovered != null) DiscoveredDevices.Remove(discovered);

        AvatarManager.DeleteAvatar(chat.DeviceAddress);
        AvatarManager.DeleteAvatar(chat.PeerId);

        _allChats.Remove(chat);
        ApplySearchFilter();

        bool isCurrent = SelectedChat == null || SelectedChat == chat || (!string.IsNullOrEmpty(chat.PeerId) && SelectedChat.PeerId == chat.PeerId) || (!string.IsNullOrEmpty(chat.DeviceAddress) && SelectedChat.DeviceAddress == chat.DeviceAddress);
        if (isCurrent)
        {
            IsMediaDrawerOpen = false;
            SelectedChat = null;
        }
        await _storageService.SaveChatsAsync(_allChats);

        StatusMessage = $"Чат «{chat.DisplayName}» удален, контакт забыт";

    }

    public static bool IsStatusKeyword(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return true;
        var lower = s.Trim().ToLowerInvariant();
        return lower.Contains("ошибка") ||
               lower.Contains("установка") ||
               lower.Contains("подключ") ||
               lower.Contains("отключ") ||
               lower.Contains("не в сети") ||
               lower.Contains("в сети") ||
               lower.Contains("ожидание") ||
               lower.Contains("не найдено");
    }

    private readonly System.Collections.Generic.List<string> _storageCatPhotos = new();
    private readonly System.Collections.Generic.List<string> _storageCatVideos = new();
    private readonly System.Collections.Generic.List<string> _storageCatAudio = new();
    private readonly System.Collections.Generic.List<string> _storageCatGifs = new();
    private readonly System.Collections.Generic.List<string> _storageCatFiles = new();
    private readonly System.Collections.Generic.List<string> _storageCatAvatars = new();
    private readonly System.Collections.Generic.List<string> _storageCatCache = new();

    private long _bytesCatPhotos = 0;
    private long _bytesCatVideos = 0;
    private long _bytesCatAudio = 0;
    private long _bytesCatGifs = 0;
    private long _bytesCatFiles = 0;
    private long _bytesCatAvatars = 0;
    private long _bytesCatCache = 0;

    private static string FormatStorageBytes(long bytes)
    {
        if (bytes <= 0) return "0 Б";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:F1} КБ";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:F1} МБ";
        double gb = mb / 1024.0;
        return $"{gb:F2} Р“Р‘";
    }

    private void UpdateClearButtonText()
    {
        long selectedBytes = 0;
        int selectedCount = 0;
        if (CbStoragePhotos) { selectedBytes += _bytesCatPhotos; selectedCount += _storageCatPhotos.Count; }
        if (CbStorageVideos) { selectedBytes += _bytesCatVideos; selectedCount += _storageCatVideos.Count; }
        if (CbStorageAudio) { selectedBytes += _bytesCatAudio; selectedCount += _storageCatAudio.Count; }
        if (CbStorageGifs) { selectedBytes += _bytesCatGifs; selectedCount += _storageCatGifs.Count; }
        if (CbStorageFiles) { selectedBytes += _bytesCatFiles; selectedCount += _storageCatFiles.Count; }
        if (CbStorageAvatars) { selectedBytes += _bytesCatAvatars; selectedCount += _storageCatAvatars.Count; }
        if (CbStorageCache) { selectedBytes += _bytesCatCache; selectedCount += _storageCatCache.Count; }

        if (selectedCount > 0)
            ClearSelectedStorageText = $"Очистить выбранное ({FormatStorageBytes(selectedBytes)})";
        else
            ClearSelectedStorageText = "Ничего не выбрано";
    }

    public async Task CalculateStorageBreakdownAsync()
    {
        await Task.Run(() =>
        {
            var pPhotos = new System.Collections.Generic.List<string>(); long bPhotos = 0;
            var pVideos = new System.Collections.Generic.List<string>(); long bVideos = 0;
            var pAudio = new System.Collections.Generic.List<string>(); long bAudio = 0;
            var pGifs = new System.Collections.Generic.List<string>(); long bGifs = 0;
            var pFiles = new System.Collections.Generic.List<string>(); long bFiles = 0;
            var pAvatars = new System.Collections.Generic.List<string>(); long bAvatars = 0;
            var pCache = new System.Collections.Generic.List<string>(); long bCache = 0;

            string baseDir = StorageService.BaseDirectory;
            if (System.IO.Directory.Exists(baseDir))
            {
                var di = new System.IO.DirectoryInfo(baseDir);
                foreach (var fi in di.EnumerateFiles("*", System.IO.SearchOption.AllDirectories))
                {
                    string name = fi.Name.ToLowerInvariant();
                    long len = fi.Length;

                    // Skip profile assets and databases
                    if (name.StartsWith("my_profile_avatar") || name.StartsWith("my_avatar") ||
                        name.StartsWith("wallpaper_img_") || name.EndsWith(".json") || name == "chats.dat")
                    {
                        continue;
                    }

                    if (name.StartsWith("avatar_") || name.StartsWith("rec_avatar_") || name.StartsWith("tmp_contact_avatar_"))
                    {
                        pAvatars.Add(fi.FullName);
                        bAvatars += len;
                    }
                    else if (name.EndsWith(".gif") || name.StartsWith("tenor_"))
                    {
                        pGifs.Add(fi.FullName);
                        bGifs += len;
                    }
                    else if (name.EndsWith(".mp4") || name.EndsWith(".mkv") || name.EndsWith(".3gp") ||
                             name.EndsWith(".webm") || name.EndsWith(".mov") || name.EndsWith(".avi") ||
                             name.StartsWith("rec_video_") || name.StartsWith("rec_circle_") || name.StartsWith("rec_videonote_"))
                    {
                        pVideos.Add(fi.FullName);
                        bVideos += len;
                    }
                    else if (name.EndsWith(".aac") || name.EndsWith(".m4a") || name.EndsWith(".opus") ||
                             name.EndsWith(".mp3") || name.EndsWith(".ogg") || name.EndsWith(".wav") ||
                             name.StartsWith("rec_voice_") || name.StartsWith("audio_") || name.StartsWith("voice_"))
                    {
                        pAudio.Add(fi.FullName);
                        bAudio += len;
                    }
                    else if (name.EndsWith(".jpg") || name.EndsWith(".jpeg") || name.EndsWith(".png") ||
                             name.EndsWith(".webp") || name.StartsWith("rec_photo_") || name.StartsWith("cache_img_") || name.StartsWith("cam_photo_"))
                    {
                        pPhotos.Add(fi.FullName);
                        bPhotos += len;
                    }
                    else if (name.StartsWith("tmp_") || name.EndsWith(".tmp") || name.EndsWith(".log") || name.EndsWith(".dat"))
                    {
                        pCache.Add(fi.FullName);
                        bCache += len;
                    }
                    else
                    {
                        pFiles.Add(fi.FullName);
                        bFiles += len;
                    }
                }
            }

            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                _storageCatPhotos.Clear(); _storageCatPhotos.AddRange(pPhotos); _bytesCatPhotos = bPhotos;
                _storageCatVideos.Clear(); _storageCatVideos.AddRange(pVideos); _bytesCatVideos = bVideos;
                _storageCatAudio.Clear(); _storageCatAudio.AddRange(pAudio); _bytesCatAudio = bAudio;
                _storageCatGifs.Clear(); _storageCatGifs.AddRange(pGifs); _bytesCatGifs = bGifs;
                _storageCatFiles.Clear(); _storageCatFiles.AddRange(pFiles); _bytesCatFiles = bFiles;
                _storageCatAvatars.Clear(); _storageCatAvatars.AddRange(pAvatars); _bytesCatAvatars = bAvatars;
                _storageCatCache.Clear(); _storageCatCache.AddRange(pCache); _bytesCatCache = bCache;

                StoragePhotosText = $"{pPhotos.Count} С„. ({FormatStorageBytes(bPhotos)})";
                StorageVideosText = $"{pVideos.Count} С„. ({FormatStorageBytes(bVideos)})";
                StorageAudioText = $"{pAudio.Count} С„. ({FormatStorageBytes(bAudio)})";
                StorageGifsText = $"{pGifs.Count} С„. ({FormatStorageBytes(bGifs)})";
                StorageFilesText = $"{pFiles.Count} С„. ({FormatStorageBytes(bFiles)})";
                StorageAvatarsText = $"{pAvatars.Count} С„. ({FormatStorageBytes(bAvatars)})";
                StorageCacheText = $"{pCache.Count} С„. ({FormatStorageBytes(bCache)})";

                long totalBytes = bPhotos + bVideos + bAudio + bGifs + bFiles + bAvatars + bCache;
                int totalCount = pPhotos.Count + pVideos.Count + pAudio.Count + pGifs.Count + pFiles.Count + pAvatars.Count + pCache.Count;
                StorageTotalText = $"Занято: {FormatStorageBytes(totalBytes)} ({totalCount} файлов)";

                UpdateClearButtonText();
            });
        });
    }

    public async Task ClearSelectedStorageAsync()
    {
        var toDelete = new System.Collections.Generic.List<string>();
        if (CbStoragePhotos) toDelete.AddRange(_storageCatPhotos);
        if (CbStorageVideos) toDelete.AddRange(_storageCatVideos);
        if (CbStorageAudio) toDelete.AddRange(_storageCatAudio);
        if (CbStorageGifs) toDelete.AddRange(_storageCatGifs);
        if (CbStorageFiles) toDelete.AddRange(_storageCatFiles);
        if (CbStorageAvatars) toDelete.AddRange(_storageCatAvatars);
        if (CbStorageCache) toDelete.AddRange(_storageCatCache);

        await Task.Run(() =>
        {
            foreach (var f in toDelete)
            {
                try { if (System.IO.File.Exists(f)) System.IO.File.Delete(f); } catch { }
            }
        });

        await CalculateStorageBreakdownAsync();
        UpdateMediaCacheSize();
        StatusMessage = "Выбранные данные успешно очищены";
    }

    public void UpdateMediaCacheSize()
    {
        try
        {
            long totalBytes = 0;
            string baseDir = StorageService.BaseDirectory;
            if (Directory.Exists(baseDir))
            {
                var di = new DirectoryInfo(baseDir);
                foreach (var fi in di.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    totalBytes += fi.Length;
                }
            }
            if (totalBytes < 1024 * 1024)
                MediaCacheSizeText = $"{totalBytes / 1024.0:F1} КБ";
            else
                MediaCacheSizeText = $"{totalBytes / (1024.0 * 1024.0):F1} МБ";
        }
        catch
        {
            MediaCacheSizeText = "-";
        }
    }

    public Task SendNetworkPacketAsync(string targetAddressOrPeer, PacketType type, byte[] payload)
        => SendNetworkPacketAsync(targetAddressOrPeer, type, payload, null);

    public async Task SendNetworkPacketAsync(string targetAddressOrPeer, PacketType type, byte[] payload, Action<long, long>? progressCallback)
    {
        if (string.IsNullOrWhiteSpace(targetAddressOrPeer)) return;
        if (targetAddressOrPeer.Equals("local_notes", StringComparison.OrdinalIgnoreCase) ||
            targetAddressOrPeer.Equals("peer_prime_notes", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var chat = FindChatByAddressOrPeer(targetAddressOrPeer);
        bool isWifi = (chat != null && !chat.IsBluetoothDevice) ||
                      targetAddressOrPeer.Contains('.') ||
                      targetAddressOrPeer.StartsWith("ip_", StringComparison.OrdinalIgnoreCase) ||
                      targetAddressOrPeer.Equals("PrimeDesktop", StringComparison.OrdinalIgnoreCase);

        if (isWifi)
        {
            if (!_companionService.IsConnected(targetAddressOrPeer))
            {
                string connectAddr = !string.IsNullOrWhiteSpace(chat?.DeviceAddress) ? chat.DeviceAddress : targetAddressOrPeer;
                await _companionService.ConnectAsync(connectAddr);
            }
            await _companionService.SendPacketAsync(targetAddressOrPeer, type, payload, progressCallback);
        }
        else
        {
            if (!_bluetoothService.IsConnected(targetAddressOrPeer))
            {
                await _bluetoothService.ConnectAsync(targetAddressOrPeer);
            }
            await _bluetoothService.SendPacketAsync(targetAddressOrPeer, type, payload, progressCallback);
        }
    }

    public async Task ConnectDeviceNetworkAsync(string targetAddressOrPeer)
    {
        if (string.IsNullOrWhiteSpace(targetAddressOrPeer)) return;
        var chat = FindChatByAddressOrPeer(targetAddressOrPeer);
        bool isWifi = (chat != null && !chat.IsBluetoothDevice) ||
                      targetAddressOrPeer.Contains('.') ||
                      targetAddressOrPeer.StartsWith("ip_", StringComparison.OrdinalIgnoreCase) ||
                      targetAddressOrPeer.Equals("PrimeDesktop", StringComparison.OrdinalIgnoreCase);

        if (isWifi)
        {
            string connectAddr = !string.IsNullOrWhiteSpace(chat?.DeviceAddress) ? chat.DeviceAddress : targetAddressOrPeer;
            await _companionService.ConnectAsync(connectAddr);
        }
        else
        {
            await _bluetoothService.ConnectAsync(targetAddressOrPeer);
        }
    }

    public async Task DisconnectDeviceNetworkAsync(string targetAddressOrPeer)
    {
        if (string.IsNullOrWhiteSpace(targetAddressOrPeer)) return;
        try { await _companionService.DisconnectAsync(targetAddressOrPeer); } catch { }
        try { await _bluetoothService.DisconnectAsync(targetAddressOrPeer); } catch { }
    }

    public async Task BroadcastMyProfileAndAvatarAsync()
    {
        try
        {
            var targetChats = _allChats.Where(c => c.IsOnline || _bluetoothService.IsConnected(c.DeviceAddress) || _companionService.IsConnected(c.DeviceAddress)).ToList();
            if (targetChats.Count == 0) return;

            byte[] profilePayload = PrimePacket.BuildProfileUpdatePayload(Settings.MyDisplayName, Settings.MyUsername, Settings.MyBio, Settings.MyAvatarFrame);
            foreach (var chat in targetChats)
            {
                string addr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                await SendNetworkPacketAsync(addr, PacketType.ProfileUpdate, profilePayload);
            }

            if (!string.IsNullOrWhiteSpace(Settings.MyAvatarPath) && File.Exists(Settings.MyAvatarPath))
            {
                byte[] avatarBytes = await File.ReadAllBytesAsync(Settings.MyAvatarPath);
                if (avatarBytes.Length > 0)
                {
                    foreach (var chat in targetChats)
                    {
                        string addr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                        await SendNetworkPacketAsync(addr, PacketType.Avatar, avatarBytes);
                        App.Log($"[Avatar] Sent my avatar ({avatarBytes.Length} bytes) to '{chat.DisplayName}' ({addr})");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            App.Log($"[Broadcast Profile ERROR] {ex.Message}");
        }
    }

    private void OnConnectionStateChanged(string address, DeviceConnectionState state, string name)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            var chat = FindChatByAddressOrPeer(address);

            if (chat == null)
            {
                // Only create chat when real connection is established!
                if (state != DeviceConnectionState.Connected)
                {
                    return;
                }

                string rawHw = _bluetoothService.ResolveHardwareAddress(address);
                if (IsSelfDevice(address, name) || IsSelfDevice(rawHw, name))
                {
                    App.Log($"[Connection] Ignoring connection from self device '{name}' ({address})");
                    return;
                }
                if (IsDeviceForgotten(address) || IsDeviceForgotten(rawHw) || IsDeviceForgotten(name))
                {
                    App.Log($"[Connection] Ignoring connection from forgotten device '{name}' ({address})");
                    return;
                }

                string peerId = _bluetoothService.ResolvePeerId(address);
                string initialName = !IsStatusKeyword(name)
                    ? DeviceAnonymizer.SanitizeDisplayName(name, rawHw)
                    : DeviceAnonymizer.SanitizeDisplayName(null, rawHw);

                chat = new ChatItem
                {
                    DeviceAddress = !string.IsNullOrWhiteSpace(rawHw) ? rawHw : address,
                    PeerId = !string.IsNullOrWhiteSpace(peerId) ? peerId : DeviceAnonymizer.GetOpaquePeerId(address),
                    DisplayName = initialName,
                    Username = DeviceAnonymizer.SanitizeUsername(null, address),
                    AvatarPath = AvatarManager.GetAvatarPath(address),
                    IsBluetoothDevice = true
                };

                _allChats.Add(chat);
                ApplySearchFilter();
                _ = _storageService.SaveChatsAsync(_allChats);
            }

            chat.ConnectionState = state;
            chat.IsOnline = (state == DeviceConnectionState.Connected);
            if (chat.IsOnline)
            {
                _ = FlushOutboxAsync(chat);
            }

            // NEVER overwrite DisplayName with status messages like 'Ошибка подключения'
            if (!string.IsNullOrWhiteSpace(name) && !IsStatusKeyword(name) && !IsGenericDeviceName(name))
            {
                chat.DisplayName = DeviceAnonymizer.SanitizeDisplayName(name, chat.DeviceAddress);
            }

            string statusDesc = state switch
            {
                DeviceConnectionState.Connected => "подключено",
                DeviceConnectionState.Connecting => "подключение...",
                _ => "отключено"
            };
            string friendlyName = !string.IsNullOrWhiteSpace(chat.DisplayName) && !DeviceAnonymizer.IsHardwareIdentifier(chat.DisplayName)
                ? chat.DisplayName
                : "Устройство";
            StatusMessage = $"{friendlyName}: {statusDesc}";

            if (state == DeviceConnectionState.Connected)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(400);
                    string target = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;

                    // 1. Send Presence ONLINE
                    try { await SendNetworkPacketAsync(target, PacketType.Presence, System.Text.Encoding.UTF8.GetBytes("ONLINE")); } catch { }
                    await Task.Delay(150);

                    // 2. Send Profile & Avatar strictly to the connected device
                    try
                    {
                        byte[] profilePayload = PrimePacket.BuildProfileUpdatePayload(Settings.MyDisplayName, Settings.MyUsername, Settings.MyBio, Settings.MyAvatarFrame);
                        await SendNetworkPacketAsync(target, PacketType.ProfileUpdate, profilePayload);
                        await Task.Delay(150);

                        if (!string.IsNullOrWhiteSpace(Settings.MyAvatarPath) && File.Exists(Settings.MyAvatarPath))
                        {
                            byte[] avatarBytes = await File.ReadAllBytesAsync(Settings.MyAvatarPath);
                            if (avatarBytes.Length > 0)
                            {
                                await SendNetworkPacketAsync(target, PacketType.Avatar, avatarBytes);
                            }
                        }
                    }
                    catch { }
                });
            }
        });
    }

    private void OnPacketReceived(string fromAddress, PacketType type, byte[] payload)

    {
        Application.Current.Dispatcher.Invoke(() =>

        {
            var chat = FindChatByAddressOrPeer(fromAddress);

            // Handle ChatDeleted robustly before device resolution
            if (type == PacketType.ChatDeleted)
            {
                string delPayload = payload != null ? System.Text.Encoding.UTF8.GetString(payload) : "";
                string? delName = null;
                string? delLogin = null;
                if (delPayload.StartsWith("DELETE_CHAT:", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = delPayload.Substring(12).Split(';');
                    foreach (var p in parts)
                    {
                        if (p.StartsWith("name=", StringComparison.OrdinalIgnoreCase)) delName = p.Substring(5).Trim();
                        else if (p.StartsWith("login=", StringComparison.OrdinalIgnoreCase)) delLogin = p.Substring(6).Trim();
                    }
                }

                var targetChat = chat ?? _allChats.FirstOrDefault(c =>
                    (!string.IsNullOrEmpty(delLogin) && string.Equals(c.Username, delLogin, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(delName) && string.Equals(c.DisplayName, delName, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(c.DeviceAddress) && (string.Equals(c.DeviceAddress, fromAddress, StringComparison.OrdinalIgnoreCase) || string.Equals(c.PeerId, fromAddress, StringComparison.OrdinalIgnoreCase))));

                if (targetChat != null)
                {
                    try
                    {
                        _ = _bluetoothService.DisconnectAsync(targetChat.DeviceAddress);
                        _ = _companionService.DisconnectAsync(targetChat.DeviceAddress);
                    }
                    catch { }

                    MarkDeviceForgotten(targetChat.DeviceAddress);
                    MarkDeviceForgotten(targetChat.PeerId);
                    if (!string.IsNullOrEmpty(targetChat.Username)) MarkDeviceForgotten(targetChat.Username);
                    _ = _storageService.SaveSettingsAsync(Settings);

                    _bluetoothService.ForgetDevice(targetChat.DeviceAddress);
                    _bluetoothService.ForgetDevice(targetChat.PeerId);
                    _companionService.ForgetDevice(targetChat.DeviceAddress);
                    _companionService.ForgetDevice(targetChat.PeerId);

                    var disc = DiscoveredDevices.FirstOrDefault(d => d.PeerId == targetChat.PeerId || d.DeviceAddress == targetChat.DeviceAddress);
                    if (disc != null) DiscoveredDevices.Remove(disc);

                    _allChats.Remove(targetChat);

                    AvatarManager.DeleteAvatar(targetChat.DeviceAddress);
                    AvatarManager.DeleteAvatar(targetChat.PeerId);
                    if (!string.IsNullOrEmpty(targetChat.Username)) AvatarManager.DeleteAvatar(targetChat.Username);

                    ApplySearchFilter();

                    bool isCurrent = SelectedChat == null || SelectedChat == targetChat ||
                                     (!string.IsNullOrEmpty(targetChat.PeerId) && SelectedChat.PeerId == targetChat.PeerId) ||
                                     (!string.IsNullOrEmpty(targetChat.DeviceAddress) && SelectedChat.DeviceAddress == targetChat.DeviceAddress);
                    if (isCurrent)
                    {
                        IsMediaDrawerOpen = false;
                        SelectedChat = null;
                    }
                    _ = _storageService.SaveChatsAsync(_allChats);

                    MainWindow.TrayService?.ShowNotification("Прайм Мессенджер", $"Собеседник {targetChat.DisplayName} удалил чат.");
                    StatusMessage = $"Собеседник {targetChat.DisplayName} удалил чат. Устройство забыто";
                }
                return;
            }

            if (chat == null)
            {
                // Ignore disconnect packets for non-existent chats
                if (type == PacketType.Disconnect)
                {
                    return;
                }

                string rawHw = _bluetoothService.ResolveHardwareAddress(fromAddress);
                if (IsSelfDevice(fromAddress) || IsSelfDevice(rawHw))
                {
                    return;
                }
                if (IsDeviceForgotten(fromAddress) || IsDeviceForgotten(rawHw))
                {
                    return;
                }

                string peerId = _bluetoothService.ResolvePeerId(fromAddress);

                chat = new ChatItem
                {
                    DeviceAddress = !string.IsNullOrWhiteSpace(rawHw) ? rawHw : fromAddress,
                    PeerId = !string.IsNullOrWhiteSpace(peerId) ? peerId : DeviceAnonymizer.GetOpaquePeerId(fromAddress),
                    DisplayName = DeviceAnonymizer.SanitizeDisplayName(null, fromAddress),
                    Username = DeviceAnonymizer.SanitizeUsername(null, fromAddress),
                    IsBluetoothDevice = true,
                    IsOnline = true
                };

                _allChats.Add(chat);
                ApplySearchFilter();
                _ = _storageService.SaveChatsAsync(_allChats);
            }

            if (type == PacketType.Text || type == PacketType.Photo || type == PacketType.Voice || type == PacketType.File)
            {
                chat.ActivityState = "IDLE";
                chat.IsTyping = false;
            }

            switch (type)

            {
                case PacketType.Text:

                    string rawText = System.Text.Encoding.UTF8.GetString(payload);

                    if (rawText.StartsWith("HANDSHAKE:", StringComparison.OrdinalIgnoreCase) ||
                        rawText.StartsWith("HANDSHAKE_ACK:", StringComparison.OrdinalIgnoreCase))
                    {
                        var (hName, hLogin, hPresence, hPlatform, hVersion, isAck) = PrimePacket.ParseHandshakePayload(payload);
                        var (extUsername, extBio, extHasBio, extFrame) = PrimePacket.ParseExtendedProfileFields(payload);

                        if (!string.IsNullOrEmpty(hName)) chat.DisplayName = DeviceAnonymizer.SanitizeDisplayName(hName, fromAddress);
                        if (!string.IsNullOrEmpty(extUsername)) chat.Username = extUsername;
                        else if (!string.IsNullOrEmpty(hLogin)) chat.Username = DeviceAnonymizer.SanitizeUsername(hLogin, fromAddress);
                        if (extHasBio) chat.Bio = extBio ?? string.Empty;
                        if (!string.IsNullOrEmpty(extFrame)) chat.AvatarFrame = extFrame;
                        if (!string.IsNullOrEmpty(hPlatform) && !hPlatform.Equals("unknown", StringComparison.OrdinalIgnoreCase))
                        {
                            chat.ClientPlatform = hPlatform;
                        }
                        if (hVersion > 0)
                        {
                            chat.RemoteVersion = hVersion;
                        }

                        chat.IsOnline = true;
                        chat.ConnectionState = DeviceConnectionState.Connected;

                        // Auto-reply to Handshake if passive peer

                        if (!isAck)

                        {
                            _ = Task.Run(async () =>

                            {
                                try

                                {
                                    byte[] ackBytes = PrimePacket.BuildHandshakePayload(Settings.MyDisplayName, Settings.MyUsername, isAck: true, Settings.MyBio, Settings.MyAvatarFrame);

                                    string targetAddr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                                    await SendNetworkPacketAsync(targetAddr, PacketType.Text, ackBytes);

                                    byte[] presBytes = System.Text.Encoding.UTF8.GetBytes("ONLINE");

                                    await SendNetworkPacketAsync(targetAddr, PacketType.Presence, presBytes);

                                }

                                catch { }

                            });

                        }

                        _ = _storageService.SaveChatsAsync(_allChats);

                        return; // Do NOT add Handshake as a chat message!

                    }

                    var (msgId, text, rId, rSender, rText) = PrimePacket.ParseTextPayload(payload);

                    // Deduplicate message
                    if (!string.IsNullOrEmpty(msgId) && chat.Messages.Any(m => m.Id == msgId))
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                byte[] ackPayload = System.Text.Encoding.UTF8.GetBytes(msgId);
                                string addr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                                await SendNetworkPacketAsync(addr, PacketType.ReadReceipt, ackPayload);
                            }
                            catch { }
                        });
                        break;
                    }

                    var msg = new ChatMessage

                    {
                        Id = msgId,

                        Sender = chat.DisplayName,

                        Text = text,

                        IsFromMe = false,

                        FormattedTime = DateTime.Now.ToString("HH:mm"),

                        ReplyToId = rId,

                        ReplyToSender = rSender,

                        ReplyToText = rText

                    };

                    PrepareMessage(chat, msg);
                    chat.Messages.Add(msg);

                    chat.LastMessage = text;

                    chat.LastMessageTime = msg.FormattedTime;

                    if (SelectedChat != chat) chat.UnreadCount++;
                    NotifyIncomingMessage(chat, text);
                    _ = _storageService.SaveChatsAsync(_allChats);

                    _ = Task.Run(async () =>

                    {
                        try

                        {
                            byte[] ackPayload = System.Text.Encoding.UTF8.GetBytes(msgId);

                            string addr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                            await SendNetworkPacketAsync(addr, PacketType.ReadReceipt, ackPayload);

                        }

                        catch { }

                    });

                    break;

                case PacketType.Photo:
                    var photoResult = PrimePacket.ParsePhotoPayload(payload);
                    if (!string.IsNullOrEmpty(photoResult.MsgId) && chat.Messages.Any(m => m.Id == photoResult.MsgId))
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                byte[] ackPayload = System.Text.Encoding.UTF8.GetBytes(photoResult.MsgId);
                                string addr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                                await SendNetworkPacketAsync(addr, PacketType.ReadReceipt, ackPayload);
                            }
                            catch { }
                        });
                        break;
                    }
                    string mediaDir = StorageService.MediaDirectory;
                    Directory.CreateDirectory(mediaDir);

                    var photoMsg = new ChatMessage
                    {
                        Id = photoResult.MsgId,
                        Sender = chat.DisplayName,
                        Text = photoResult.Caption,
                        Type = PacketType.Photo,
                        IsFromMe = false,
                        FormattedTime = DateTime.Now.ToString("HH:mm")
                    };

                    if (photoResult.IsCollage)
                    {
                        var cPaths = new List<string>();
                        for (int i = 0; i < photoResult.Items.Count; i++)
                        {
                            string ext = (i < photoResult.ItemExtensions.Count && !string.IsNullOrWhiteSpace(photoResult.ItemExtensions[i]))
                                ? photoResult.ItemExtensions[i].TrimStart('.')
                                : (i < photoResult.ItemIsVideo.Count && photoResult.ItemIsVideo[i] ? "mp4" : "jpg");
                            string cPath = Path.Combine(mediaDir, $"collage_{photoResult.MsgId}_{i}.{ext}");
                            File.WriteAllBytes(cPath, photoResult.Items[i]);
                            cPaths.Add(cPath);
                        }
                        photoMsg.FilePath = cPaths.FirstOrDefault();
                        photoMsg.FileName = Path.GetFileName(photoMsg.FilePath);
                        photoMsg.SetCollagePaths(cPaths);
                        chat.LastMessage = string.IsNullOrWhiteSpace(photoResult.Caption) ? "📷 Коллаж" : $"📷 {photoResult.Caption}";
                    }
                    else if (photoResult.Items.Count > 0)
                    {
                        string sPath = Path.Combine(mediaDir, $"photo_{photoResult.MsgId}.jpg");
                        File.WriteAllBytes(sPath, photoResult.Items[0]);
                        photoMsg.FilePath = sPath;
                        photoMsg.FileName = Path.GetFileName(sPath);
                        photoMsg.FileSizeBytes = photoResult.Items[0].Length;
                        chat.LastMessage = string.IsNullOrWhiteSpace(photoResult.Caption) ? "📷 Фотография" : $"📷 {photoResult.Caption}";
                    }

                    PrepareMessage(chat, photoMsg);
                    chat.Messages.Add(photoMsg);
                    chat.LastMessageTime = photoMsg.FormattedTime;
                    if (SelectedChat != chat) chat.UnreadCount++;
                    NotifyIncomingMessage(chat, chat.LastMessage);
                    _ = _storageService.SaveChatsAsync(_allChats);

                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            byte[] ackPayload = System.Text.Encoding.UTF8.GetBytes(photoResult.MsgId);
                            string addr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                            await SendNetworkPacketAsync(addr, PacketType.ReadReceipt, ackPayload);
                        }
                        catch { }
                    });
                    break;

                case PacketType.File:
                    var (fMsgId, fName, fDuration, fIsVoice, fBytes, fCaption) = PrimePacket.ParseFilePayload(payload);
                    if (!string.IsNullOrEmpty(fMsgId) && chat.Messages.Any(m => m.Id == fMsgId))
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                byte[] ackPayload = System.Text.Encoding.UTF8.GetBytes(fMsgId);
                                string addr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                                await SendNetworkPacketAsync(addr, PacketType.ReadReceipt, ackPayload);
                            }
                            catch { }
                        });
                        break;
                    }
                    string fDir = StorageService.MediaDirectory;
                    Directory.CreateDirectory(fDir);
                    string fPath = Path.Combine(fDir, $"file_{DateTime.Now:yyyyMMdd_HHmmss}_{fName}");
                    File.WriteAllBytes(fPath, fBytes);

                    string lowerName = fName.ToLowerInvariant();
                    bool isVoiceMsg = fIsVoice || lowerName.Contains("voice_") || lowerName.StartsWith("rec_voice_") || lowerName.EndsWith(".opus");
                    bool isAudioMsg = !isVoiceMsg && (lowerName.EndsWith(".mp3") || lowerName.EndsWith(".m4a") || lowerName.EndsWith(".aac") || lowerName.EndsWith(".wav") || lowerName.EndsWith(".ogg") || lowerName.EndsWith(".flac"));
                    bool isPhotoMsg = !isVoiceMsg && !isAudioMsg && (lowerName.EndsWith(".jpg") || lowerName.EndsWith(".jpeg") || lowerName.EndsWith(".png") || lowerName.EndsWith(".webp") || lowerName.EndsWith(".gif"));
                    bool isVideoFile = !isVoiceMsg && !isAudioMsg && !isPhotoMsg && (lowerName.EndsWith(".mp4") || lowerName.EndsWith(".mkv") || lowerName.EndsWith(".mov") || lowerName.EndsWith(".avi") || lowerName.EndsWith(".webm"));

                    // A Video Note (кружочек) is strictly a video specifically tagged with VIDEO_NOTE or with vn_/rec_circle_/rec_videonote_ prefix
                    bool isVideoNote = isVideoFile && (
                        (!string.IsNullOrEmpty(fCaption) && fCaption.StartsWith("VIDEO_NOTE:", StringComparison.OrdinalIgnoreCase)) ||
                        lowerName.StartsWith("vn_") ||
                        lowerName.StartsWith("rec_circle_") ||
                        lowerName.StartsWith("rec_videonote_")
                    );

                    int parsedRadius = 50;
                    string shapeTag = "";
                    if (!string.IsNullOrEmpty(fCaption) && fCaption.StartsWith("VIDEO_NOTE:", StringComparison.OrdinalIgnoreCase))
                    {
                        shapeTag = fCaption.Substring("VIDEO_NOTE:".Length).Trim();
                    }
                    else if (fName.StartsWith("vn_", StringComparison.OrdinalIgnoreCase))
                    {
                        string withoutExt = Path.GetFileNameWithoutExtension(fName);
                        var fnParts = withoutExt.Split('_');
                        if (fnParts.Length >= 3) shapeTag = fnParts[2].Trim();
                    }

                    if (!string.IsNullOrWhiteSpace(shapeTag))
                    {
                        if (int.TryParse(shapeTag, out int r))
                            parsedRadius = Math.Clamp(r, 0, 50);
                        else if (shapeTag.Equals("square", StringComparison.OrdinalIgnoreCase))
                            parsedRadius = 0;
                        else if (shapeTag.Equals("circle", StringComparison.OrdinalIgnoreCase))
                            parsedRadius = 50;
                        else if (shapeTag.Equals("star", StringComparison.OrdinalIgnoreCase))
                            parsedRadius = 35;
                        else if (shapeTag.Equals("prime", StringComparison.OrdinalIgnoreCase))
                            parsedRadius = 25;
                    }

                    var incomingFileMsg = new ChatMessage
                    {
                        Id = fMsgId,
                        Sender = chat.DisplayName,
                        Text = !string.IsNullOrWhiteSpace(fCaption) ? fCaption : fName,
                        FilePath = fPath,
                        FileName = fName,
                        FileSizeBytes = fBytes.Length,
                        Duration = !string.IsNullOrWhiteSpace(fDuration) && fDuration != "00:00" ? fDuration : (isVoiceMsg ? "0:00" : ""),
                        Type = isPhotoMsg ? PacketType.Photo : (isVoiceMsg ? PacketType.Voice : PacketType.File),
                        IsVideoNote = isVideoNote,
                        VideoNoteRadiusPercent = parsedRadius,
                        IsFromMe = false,
                        FormattedTime = DateTime.Now.ToString("HH:mm")
                    };

                    PrepareMessage(chat, incomingFileMsg);
                    chat.Messages.Add(incomingFileMsg);
                    if (isVoiceMsg) chat.LastMessage = "🎤 Голосовое сообщение";
                    else if (isVideoNote) chat.LastMessage = "📹 Видеосообщение";
                    else if (!string.IsNullOrWhiteSpace(fCaption)) chat.LastMessage = $"📎 {fCaption}";
                    else if (isVideoFile) chat.LastMessage = $"🎥 {fName}";
                    else if (isPhotoMsg) chat.LastMessage = $"📷 {fName}";
                    else if (isAudioMsg) chat.LastMessage = $"🎵 {fName}";
                    else chat.LastMessage = $"📎 {fName}";
                    chat.LastMessageTime = incomingFileMsg.FormattedTime;
                    if (SelectedChat != chat) chat.UnreadCount++;
                    NotifyIncomingMessage(chat, chat.LastMessage);
                    _ = _storageService.SaveChatsAsync(_allChats);
                    OnPropertyChanged(nameof(SharedMedia));
                    OnPropertyChanged(nameof(SharedMediaList));
                    OnPropertyChanged(nameof(SharedFiles));
                    OnPropertyChanged(nameof(SharedFileList));
                    OnPropertyChanged(nameof(SharedGifsList));
                    OnPropertyChanged(nameof(SharedAudio));
                    OnPropertyChanged(nameof(SharedMediaCount));
                    OnPropertyChanged(nameof(SharedFilesCount));
                    OnPropertyChanged(nameof(SharedGifsCount));
                    OnPropertyChanged(nameof(SharedAudioCount));
                    OnPropertyChanged(nameof(HasSharedMedia));
                    OnPropertyChanged(nameof(HasSharedFiles));
                    OnPropertyChanged(nameof(HasSharedGifs));
                    OnPropertyChanged(nameof(HasSharedAudio));

                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            byte[] ackPayload = System.Text.Encoding.UTF8.GetBytes(fMsgId);
                            string addr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                            await SendNetworkPacketAsync(addr, PacketType.ReadReceipt, ackPayload);
                        }
                        catch { }
                    });
                    break;

                case PacketType.Typing:
                    string typingData = System.Text.Encoding.UTF8.GetString(payload).Trim();
                    string action = "TYPING";
                    if (typingData.StartsWith("STATE:", StringComparison.OrdinalIgnoreCase))
                    {
                        action = typingData.Substring(6).Trim();
                    }
                    else if (!string.IsNullOrEmpty(typingData))
                    {
                        action = typingData;
                    }

                    string chatIdKey = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;
                    if (string.IsNullOrWhiteSpace(chatIdKey)) chatIdKey = chat.DisplayName;

                    if (_chatActivityTimers.TryGetValue(chatIdKey, out var existingTimer))
                    {
                        existingTimer.Stop();
                        _chatActivityTimers.Remove(chatIdKey);
                    }

                    if (string.Equals(action, "IDLE", StringComparison.OrdinalIgnoreCase))
                    {
                        chat.IsTyping = false;
                        chat.ActivityState = "IDLE";
                    }
                    else
                    {
                        chat.ActivityState = action;
                        chat.IsTyping = action.Equals("TYPING", StringComparison.OrdinalIgnoreCase);

                        double timeoutSeconds = 5.0;
                        var upper = action.ToUpperInvariant();
                        if (upper.StartsWith("RECORDING") || upper.StartsWith("SENDING")) timeoutSeconds = 12.0;
                        else if (upper.StartsWith("SELECTING") || upper.StartsWith("VIEWING") || upper.StartsWith("LISTENING")) timeoutSeconds = 7.0;
                        else if (upper == "TYPING") timeoutSeconds = 4.5;

                        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(timeoutSeconds) };
                        timer.Tick += (s, e) =>
                        {
                            timer.Stop();
                            _chatActivityTimers.Remove(chatIdKey);
                            if (chat.ActivityState == action)
                            {
                                chat.ActivityState = "IDLE";
                                chat.IsTyping = false;
                            }
                        };
                        _chatActivityTimers[chatIdKey] = timer;
                        timer.Start();
                    }
                    break;

                case PacketType.Edit:
                    var (editId, editText) = PrimePacket.ParseEditMessagePayload(payload);
                    var msgToEdit = chat.Messages.FirstOrDefault(m => m.Id == editId);
                    if (msgToEdit != null)
                    {
                        msgToEdit.Text = editText;
                        msgToEdit.IsEdited = true;
                        if (chat.Messages.LastOrDefault() == msgToEdit)
                        {
                            chat.LastMessage = editText;
                        }
                        _ = _storageService.SaveChatsAsync(_allChats);
                    }
                    break;

                case PacketType.DeleteMessage:
                    string delId = PrimePacket.ParseDeleteMessagePayload(payload);
                    var msgToDelete = chat.Messages.FirstOrDefault(m => m.Id == delId);
                    if (msgToDelete != null)
                    {
                        chat.Messages.Remove(msgToDelete);
                        if (chat.PinnedMessageId == delId)
                        {
                            chat.PinnedMessageId = null;
                            chat.PinnedMessageText = null;
                            chat.PinnedMessageSender = null;
                        }
                        if (ReplyMessage?.Id == delId) ReplyMessage = null;
                        if (EditingMessage?.Id == delId) EditingMessage = null;
                        var newLast = chat.Messages.LastOrDefault();
                        chat.LastMessage = FormatMessageSummary(newLast);
                        chat.LastMessageTime = newLast?.FormattedTime ?? "";
                        _ = _storageService.SaveChatsAsync(_allChats);
                    }
                    break;

                case PacketType.Voice:
                    // Android uses 0x10 for TYPE_SYNC_DELETIONS (UTF-8 list of deleted message IDs)
                    if (payload != null && payload.Length > 0 && payload.Length < 65536)
                    {
                        bool looksLikeAudio = (payload.Length >= 8 && payload[4] == (byte)'f' && payload[5] == (byte)'t' && payload[6] == (byte)'y' && payload[7] == (byte)'p')
                                           || (payload.Length >= 4 && payload[0] == (byte)'R' && payload[1] == (byte)'I' && payload[2] == (byte)'F' && payload[3] == (byte)'F')
                                           || (payload.Length >= 4 && payload[0] == (byte)'O' && payload[1] == (byte)'g' && payload[2] == (byte)'g' && payload[3] == (byte)'S')
                                           || (payload.Length >= 3 && payload[0] == (byte)'I' && payload[1] == (byte)'D' && payload[2] == (byte)'3');
                        if (!looksLikeAudio)
                        {
                            string syncStr = System.Text.Encoding.UTF8.GetString(payload).Trim();
                            if (syncStr.StartsWith("SYNC_DELETIONS:", StringComparison.OrdinalIgnoreCase) ||
                                (syncStr.StartsWith("[") && syncStr.EndsWith("]")) ||
                                !syncStr.Any(ch => char.IsControl(ch) && ch != '\r' && ch != '\n' && ch != '\t'))
                            {
                                if (syncStr.StartsWith("SYNC_DELETIONS:", StringComparison.OrdinalIgnoreCase))
                                    syncStr = syncStr.Substring(15);
                                syncStr = syncStr.Trim('[', ']', '"', ' ');
                                var ids = syncStr.Split(new[] { '\n', '\r', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                                    .Select(s => s.Trim(' ', '"', '\''))
                                    .Where(s => !string.IsNullOrEmpty(s))
                                    .ToHashSet(StringComparer.Ordinal);
                                if (ids.Count > 0)
                                {
                                    bool anyRemoved = false;
                                    for (int ri = chat.Messages.Count - 1; ri >= 0; ri--)
                                    {
                                        if (ids.Contains(chat.Messages[ri].Id))
                                        {
                                            if (chat.PinnedMessageId == chat.Messages[ri].Id)
                                            {
                                                chat.PinnedMessageId = null;
                                                chat.PinnedMessageText = null;
                                                chat.PinnedMessageSender = null;
                                            }
                                            chat.Messages.RemoveAt(ri);
                                            anyRemoved = true;
                                        }
                                    }
                                    if (anyRemoved)
                                    {
                                        var nl = chat.Messages.LastOrDefault();
                                        chat.LastMessage = FormatMessageSummary(nl);
                                        chat.LastMessageTime = nl?.FormattedTime ?? "";
                                        _ = _storageService.SaveChatsAsync(_allChats);
                                    }
                                    break;
                                }
                            }
                        }
                    }

                    if (payload == null || payload.Length == 0) break;

                    string voiceDir = StorageService.MediaDirectory;

                    Directory.CreateDirectory(voiceDir);

                    string voicePath = Path.Combine(voiceDir, $"voice_recv_{Guid.NewGuid():N}.wav");

                    File.WriteAllBytes(voicePath, payload);

                    var voiceMsg = new ChatMessage

                    {
                        Sender = chat.DisplayName,

                        FilePath = voicePath,

                        FileName = Path.GetFileName(voicePath),

                        FileSizeBytes = payload.Length,

                        Duration = "0:00",

                        IsFromMe = false,

                        Type = PacketType.Voice,

                        FormattedTime = DateTime.Now.ToString("HH:mm")

                    };

                    PrepareMessage(chat, voiceMsg);
                    chat.Messages.Add(voiceMsg);

                    chat.LastMessage = "🎤 Голосовое сообщение";

                    chat.LastMessageTime = voiceMsg.FormattedTime;

                    if (SelectedChat != chat) chat.UnreadCount++;
                    NotifyIncomingMessage(chat, chat.LastMessage);
                    _ = _storageService.SaveChatsAsync(_allChats);

                    break;

                case PacketType.Reaction:
                    RunOnUIThread(() =>
                    {
                        var (rxMsgId, rxEmoji, rxAuthor) = PrimePacket.ParseReactionPayload(payload);
                        App.Log($"[Reaction] Received: msgId='{rxMsgId}', emoji='{rxEmoji}', author='{rxAuthor}'");

                        var targetMsg = chat.Messages.FirstOrDefault(m => m.Id == rxMsgId);
                        if (targetMsg == null && !string.IsNullOrEmpty(rxMsgId))
                        {
                            targetMsg = chat.Messages.FirstOrDefault(m => m.Id.Contains(rxMsgId) || rxMsgId.Contains(m.Id));
                        }

                        if (targetMsg == null)
                        {
                            targetMsg = chat.Messages.LastOrDefault();
                        }

                        if (targetMsg != null)
                        {
                            string myName = !string.IsNullOrWhiteSpace(Settings?.MyDisplayName) ? Settings.MyDisplayName : "Я";
                            targetMsg.SetUserReaction(rxAuthor, rxEmoji, myName);
                            _ = _storageService.SaveChatsAsync(_allChats);
                            App.Log($"[Reaction] Updated message '{targetMsg.Id}' with reaction '{rxEmoji}' by '{rxAuthor}'");
                        }
                    });
                    break;

                case PacketType.ProfileUpdate:

                    var (newName, newLogin) = PrimePacket.ParseProfileUpdatePayload(payload);
                    var (updUsername, updBio, updHasBio, updFrame) = PrimePacket.ParseExtendedProfileFields(payload);

                    if (!string.IsNullOrEmpty(newName)) chat.DisplayName = DeviceAnonymizer.SanitizeDisplayName(newName);

                    if (!string.IsNullOrEmpty(updUsername)) chat.Username = updUsername;
                    else if (!string.IsNullOrEmpty(newLogin)) chat.Username = DeviceAnonymizer.SanitizeUsername(newLogin);

                    if (updHasBio) chat.Bio = updBio ?? string.Empty;
                    if (!string.IsNullOrEmpty(updFrame)) chat.AvatarFrame = updFrame;
                    _ = _storageService.SaveChatsAsync(_allChats);

                    break;

                case PacketType.Avatar:
                    try
                    {
                        if (payload == null || payload.Length == 0)
                        {
                            chat.AvatarPath = null;
                            chat.AvatarHistory.Clear();
                            AvatarManager.DeleteAvatar(chat.PeerId);
                            if (!string.IsNullOrEmpty(chat.DeviceAddress))
                                AvatarManager.DeleteAvatar(chat.DeviceAddress);
                            _ = _storageService.SaveChatsAsync(_allChats);
                            break;
                        }

                        // Fast check: if payload is identical to current avatar, ignore duplicate update
                        string? currentPath = chat.CurrentAvatarDisplayPath ?? chat.AvatarPath;
                        if (!string.IsNullOrEmpty(currentPath) && File.Exists(currentPath))
                        {
                            string? currentHash = AvatarManager.ComputeFileSha256(currentPath);
                            string incomingHash = AvatarManager.ComputeSha256(payload);
                            if (!string.IsNullOrEmpty(currentHash) && string.Equals(currentHash, incomingHash, StringComparison.OrdinalIgnoreCase))
                            {
                                // Byte-for-byte identical, no change!
                                break;
                            }
                        }

                        string? newAvatarPath = AvatarManager.SaveAvatarBytesToHistory(chat.PeerId, payload);
                        if (!string.IsNullOrEmpty(newAvatarPath))
                        {
                            chat.AddAvatarToHistory(newAvatarPath);
                            chat.DeduplicateAvatarHistory();
                            App.Log($"[Avatar] Saved to history and updated avatar for '{chat.DisplayName}' ({payload.Length} bytes)");
                            _ = _storageService.SaveChatsAsync(_allChats);
                        }
                    }
                    catch (Exception avEx)
                    {
                        App.Log($"[Avatar ERROR] Failed to save avatar for '{chat.PeerId}': {avEx.Message}");
                    }
                    break;

                case PacketType.Cover:
                    try
                    {
                        if (payload == null || payload.Length == 0)
                        {
                            chat.CoverPath = null;
                        }
                        else
                        {
                            string coverFile = Path.Combine(StorageService.MediaDirectory, $"cover_{chat.PeerId}.jpg");
                            Directory.CreateDirectory(StorageService.MediaDirectory);
                            File.WriteAllBytes(coverFile, payload!);
                            chat.CoverPath = coverFile;
                            App.Log($"[Cover] Updated cover for '{chat.DisplayName}' ({payload.Length} bytes)");
                        }
                        _ = _storageService.SaveChatsAsync(_allChats);
                    }
                    catch (Exception covEx)
                    {
                        App.Log($"[Cover ERROR] Failed to save cover for '{chat.PeerId}': {covEx.Message}");
                    }
                    break;

                case PacketType.StickerPack:
                case PacketType.StickerPackRequest:
                    App.Log($"[Protocol] Received {type} ({payload?.Length ?? 0} bytes) from '{chat.DisplayName}'");
                    break;

                case PacketType.ReadReceipt:

                    string ackId = System.Text.Encoding.UTF8.GetString(payload).Trim();

                    var myMsg = chat.Messages.FirstOrDefault(m => m.Id == ackId);

                    if (myMsg != null)

                    {
                        myMsg.IsDelivered = true;

                        myMsg.IsRead = true;
                        _ = _storageService.SaveChatsAsync(_allChats);

                    }

                    break;

                case PacketType.Ping:

                    chat.IsOnline = true;

                    break;

                case PacketType.Ack:

                    chat.IsOnline = true;

                    break;

                case PacketType.Presence:

                    string pres = System.Text.Encoding.UTF8.GetString(payload).Trim();

                    chat.IsOnline = pres.StartsWith("ONLINE", StringComparison.OrdinalIgnoreCase);
                    chat.ConnectionState = chat.IsOnline ? DeviceConnectionState.Connected : DeviceConnectionState.Disconnected;

                    break;


                case PacketType.ChatDeleted:
                    try
                    {
                        _ = _bluetoothService.DisconnectAsync(chat.DeviceAddress);
                        _ = _companionService.DisconnectAsync(chat.DeviceAddress);
                    }
                    catch { }

                    MarkDeviceForgotten(chat.DeviceAddress);
                    MarkDeviceForgotten(chat.PeerId);
                    _ = _storageService.SaveSettingsAsync(Settings);

                    _bluetoothService.ForgetDevice(chat.DeviceAddress);
                    _bluetoothService.ForgetDevice(chat.PeerId);
                    _companionService.ForgetDevice(chat.DeviceAddress);
                    _companionService.ForgetDevice(chat.PeerId);

                    var disc = DiscoveredDevices.FirstOrDefault(d => d.PeerId == chat.PeerId || d.DeviceAddress == chat.DeviceAddress);
                    if (disc != null) DiscoveredDevices.Remove(disc);

                    _allChats.Remove(chat);

                    AvatarManager.DeleteAvatar(chat.DeviceAddress);
                    AvatarManager.DeleteAvatar(chat.PeerId);

                    ApplySearchFilter();

                    bool isCurrent = SelectedChat == null || SelectedChat == chat || (!string.IsNullOrEmpty(chat.PeerId) && SelectedChat.PeerId == chat.PeerId) || (!string.IsNullOrEmpty(chat.DeviceAddress) && SelectedChat.DeviceAddress == chat.DeviceAddress);
                    if (isCurrent)
                    {
                        IsMediaDrawerOpen = false;
                        SelectedChat = null;
                    }
                    _ = _storageService.SaveChatsAsync(_allChats);

                    MainWindow.TrayService?.ShowNotification("Прайм Мессенджер", $"Собеседник {chat.DisplayName} удалил чат.");
                    StatusMessage = $"Собеседник {chat.DisplayName} удалил чат. Устройство забыто";
                    break;

            }

            _ = _storageService.SaveChatsAsync(_allChats);

        });

    }

    private void NotifyIncomingMessage(ChatItem chat, string messageText)
    {
        if (chat == null || chat.IsMuted) return;

        SoundEffectService.PlayReceived(Settings);

        if (Settings.ShowToastNotifications)
        {
            bool isCurrentChatFocused = Application.Current != null &&
                                        Application.Current.MainWindow != null &&
                                        Application.Current.MainWindow.IsActive &&
                                        SelectedChat == chat;
            if (!isCurrentChatFocused)
            {
                string preview = Settings.ShowMessagePreviewInNotifications ? messageText : "Новое сообщение";
                ToastNotificationService.Show(chat, preview, targetChat =>
                {
                    if (Application.Current != null && Application.Current.MainWindow != null)
                    {
                        if (Application.Current.MainWindow.WindowState == WindowState.Minimized)
                            Application.Current.MainWindow.WindowState = WindowState.Normal;
                        Application.Current.MainWindow.Activate();
                    }
                    SelectedChat = targetChat;
                });
            }
        }
        else
        {
            MainWindow.TrayService?.ShowNotification(chat.DisplayName, messageText);
        }
    }

    private void OnNetworkError(string source, string message)
    {
        RunOnUIThread(() =>
        {
            var chat = FindChatByAddressOrPeer(source);
            string sender = chat != null && !DeviceAnonymizer.IsHardwareIdentifier(chat.DisplayName)
                ? chat.DisplayName
                : "Связь";
            string cleanMsg = SanitizeStatusText(message);
            StatusMessage = $"{sender}: {cleanMsg}";
        });
    }

    private void OnTransferProgressChanged(string peerId, PacketType type, long current, long total)
    {
        if (total <= 0) return;
        var chat = FindChatByAddressOrPeer(peerId);
        if (chat == null) return;

        RunOnUIThread(() =>
        {
            IsIncomingTransferActive = false;
            IncomingTransferProgress = 0;
            IncomingTransferText = string.Empty;

            if (current < total)
            {
                // Only override ActivityState if not already set to a specific state (such as SENDING_VIDEO_NOTE or RECORDING_VIDEO_NOTE)
                if (string.IsNullOrEmpty(chat.ActivityState) ||
                    chat.ActivityState.Equals("IDLE", StringComparison.OrdinalIgnoreCase) ||
                    chat.ActivityState.Equals("TYPING", StringComparison.OrdinalIgnoreCase))
                {
                    chat.ActivityState = type switch
                    {
                        PacketType.Photo => "SENDING_MEDIA",
                        PacketType.Voice => "SENDING_VOICE",
                        PacketType.File => "SENDING_FILE",
                        _ => "SENDING_FILE"
                    };
                }
            }
            else
            {
                chat.ActivityState = "IDLE";
                chat.IsTyping = false;
            }
        });
    }

    #region Outbox Auto-Delivery Queue

    private class QueuedOutboxItem
    {
        public PacketType Type { get; set; }
        public byte[] Payload { get; set; } = Array.Empty<byte>();
        public ChatMessage? Message { get; set; }
    }

    private readonly ConcurrentDictionary<string, ConcurrentQueue<QueuedOutboxItem>> _pendingOutbox = new(StringComparer.OrdinalIgnoreCase);

    public void QueueOutboxPacket(string targetAddressOrPeer, PacketType type, byte[] payload, ChatMessage? message)
    {
        var chat = FindChatByAddressOrPeer(targetAddressOrPeer);
        string key = chat?.Id ?? targetAddressOrPeer;
        var queue = _pendingOutbox.GetOrAdd(key, _ => new ConcurrentQueue<QueuedOutboxItem>());
        queue.Enqueue(new QueuedOutboxItem { Type = type, Payload = payload, Message = message });
    }

    private async Task FlushOutboxAsync(ChatItem chat)
    {
        if (chat == null || !chat.IsOnline) return;
        string key = chat.Id;
        string targetAddr = !string.IsNullOrWhiteSpace(chat.DeviceAddress) ? chat.DeviceAddress : chat.PeerId;

        if (_pendingOutbox.TryGetValue(key, out var queue) && !queue.IsEmpty)
        {
            while (queue.TryDequeue(out var item))
            {
                try
                {
                    if (item.Message != null)
                    {
                        RunOnUIThread(() =>
                        {
                            item.Message.IsTransferring = true;
                            item.Message.TransferProgress = 0;
                        });
                    }

                    DateTime flushStartTime = DateTime.UtcNow;
                    Action<long, long>? onProgress = null;
                    if (item.Message != null)
                    {
                        onProgress = (sent, total) =>
                        {
                            if (total <= 0) return;
                            double pct = Math.Min(99.0, (double)sent / total * 100.0);
                            double elapsed = (DateTime.UtcNow - flushStartTime).TotalSeconds;
                            string speed = elapsed > 0.3 ? $"{sent / elapsed / 1024.0:F0} КБ/с" : "";
                            RunOnUIThread(() =>
                            {
                                item.Message.TransferProgress = pct;
                                item.Message.TransferSpeedText = speed;
                            });
                        };
                    }

                    await SendNetworkPacketAsync(targetAddr, item.Type, item.Payload, onProgress);
                    if (item.Message != null)
                    {
                        RunOnUIThread(() =>
                        {
                            item.Message.TransferProgress = 100;
                            item.Message.IsTransferring = false;
                            item.Message.TransferSpeedText = string.Empty;
                            item.Message.IsDelivered = true;
                        });
                    }
                }
                catch (Exception ex)
                {
                    if (item.Message != null)
                    {
                        RunOnUIThread(() =>
                        {
                            item.Message.IsTransferring = false;
                        });
                    }
                    App.Log($"[Outbox] Failed to send queued packet to '{chat.DisplayName}': {ex.Message}");
                    queue.Enqueue(item);
                    break;
                }
            }
        }

        // Synchronization matching Android ChatPersonActivity.flushPendingMessages:
        // Automatically resend any undelivered messages from chat history upon reconnection
        try
        {
            var undeliveredMessages = chat.Messages
                .Where(m => m.IsFromMe && !m.IsDelivered && !string.IsNullOrEmpty(m.Text))
                .ToList();

            foreach (var m in undeliveredMessages)
            {
                if (!chat.IsOnline) break;
                try
                {
                    byte[] payload = PrimePacket.BuildTextPayload(m.Id, m.Text, m.ReplyToId, m.ReplyToSender, m.ReplyToText);
                    await SendNetworkPacketAsync(targetAddr, PacketType.Text, payload);
                    RunOnUIThread(() =>
                    {
                        m.IsDelivered = true;
                    });
                    App.Log($"[Outbox Sync] Resent pending message '{m.Id}' to '{chat.DisplayName}'");
                }
                catch (Exception ex)
                {
                    App.Log($"[Outbox Sync] Failed to resend pending message '{m.Id}': {ex.Message}");
                    break;
                }
            }
        }
        catch { }

        await _storageService.SaveChatsAsync(_allChats);
    }

    public void FlushStorageSync()
    {
        try
        {
            _storageService.SaveChatsSync(_allChats);
            _storageService.SaveSettingsSync(Settings);
        }
        catch (Exception ex)
        {
            App.Log($"[FlushStorageSync ERROR] {ex.Message}");
        }
    }

    #endregion
}

