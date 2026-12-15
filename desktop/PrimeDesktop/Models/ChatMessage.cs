using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows;

namespace PrimeDesktop.Models;

public class ChatMessage : INotifyPropertyChanged
{
    private string _text = string.Empty;
    private bool _isDelivered;
    private bool _isRead;
    private bool _isEdited;
    private bool _isPlaying;
    private double _playbackProgress;
    private string _currentPlayTime = "0:00";
    private double _playbackSpeed = 1.0;
    private double[]? _waveform;
    private bool _isVideoPlaying = true;
    private bool _isVideoMuted;
    private double _videoSpeed = 1.0;
    private string? _reaction;
    private string? _reactionAuthor;
    private bool _isVideoNote;
    private bool _isTransferring;
    private double _transferProgress;
    private string _transferSpeedText = string.Empty;
    private bool _isGroupedWithPrevious;
    private bool _isGroupedWithNext;

    [JsonIgnore]
    public bool IsGroupedWithPrevious
    {
        get => _isGroupedWithPrevious;
        set
        {
            if (SetField(ref _isGroupedWithPrevious, value))
            {
                OnPropertyChanged(nameof(BubbleGroupMargin));
                OnPropertyChanged(nameof(GroupedBubbleCornerRadius));
            }
        }
    }

    [JsonIgnore]
    public bool IsGroupedWithNext
    {
        get => _isGroupedWithNext;
        set
        {
            if (SetField(ref _isGroupedWithNext, value))
            {
                OnPropertyChanged(nameof(GroupedBubbleCornerRadius));
            }
        }
    }

    [JsonIgnore]
    public Thickness BubbleGroupMargin => _isGroupedWithPrevious ? new Thickness(0, 1, 0, 1) : new Thickness(0, 6, 0, 1);

    [JsonIgnore]
    public CornerRadius GroupedBubbleCornerRadius
    {
        get
        {
            const double full = 16;
            const double tight = 5;
            if (!_isGroupedWithPrevious && !_isGroupedWithNext)
                return new CornerRadius(full);

            if (IsFromMe)
            {
                double topRight = _isGroupedWithPrevious ? tight : full;
                double bottomRight = _isGroupedWithNext ? tight : full;
                return new CornerRadius(full, topRight, bottomRight, full);
            }
            else
            {
                double topLeft = _isGroupedWithPrevious ? tight : full;
                double bottomLeft = _isGroupedWithNext ? tight : full;
                return new CornerRadius(topLeft, full, full, bottomLeft);
            }
        }
    }

    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Sender { get; set; } = string.Empty;
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public string FormattedTime { get; set; } = DateTime.Now.ToString("HH:mm");
    public bool IsFromMe { get; set; }
    public PacketType Type { get; set; } = PacketType.Text;

    public string Text
    {
        get => _text;
        set
        {
            if (SetField(ref _text, value))
            {
                OnPropertyChanged(nameof(DisplayText));
                OnPropertyChanged(nameof(HasText));
                OnPropertyChanged(nameof(HasRegularText));
                OnPropertyChanged(nameof(IsEmojiOnly));
                OnPropertyChanged(nameof(MessageFontSize));
                OnPropertyChanged(nameof(BubblePadding));
                OnPropertyChanged(nameof(IsRich));
                RefreshChecklist();
                TryLoadLinkPreview();
            }
        }
    }

    public bool IsDelivered
    {
        get => _isDelivered;
        set { if (SetField(ref _isDelivered, value)) OnPropertyChanged(nameof(StatusTick)); }
    }

    public bool IsRead
    {
        get => _isRead;
        set { if (SetField(ref _isRead, value)) OnPropertyChanged(nameof(StatusTick)); }
    }

    public bool IsEdited
    {
        get => _isEdited;
        set => SetField(ref _isEdited, value);
    }

    // Multi-reaction support: Map of authorLogin -> emoji
    private Dictionary<string, string> _userReactions = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> UserReactions
    {
        get => _userReactions;
        set
        {
            _userReactions = value != null ? new Dictionary<string, string>(value, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
            UpdateReactionGroups();
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasReactions));
            OnPropertyChanged(nameof(HasReaction));
        }
    }

    [JsonIgnore]
    public ObservableCollection<ReactionGroup> ReactionGroups { get; } = new();

    [JsonIgnore]
    public bool HasReactions => ReactionGroups.Count > 0;

    public void SetUserReaction(string author, string? emoji, string myDisplayName)
    {
        if (string.IsNullOrWhiteSpace(author))
            author = !string.IsNullOrWhiteSpace(myDisplayName) ? myDisplayName : "me";

        if (string.IsNullOrWhiteSpace(emoji) || "REMOVE".Equals(emoji, StringComparison.OrdinalIgnoreCase))
        {
            _userReactions.Remove(author);
        }
        else
        {
            _userReactions[author] = emoji;
        }

        UpdateReactionGroups(myDisplayName);
    }

    public string? GetMyReaction(string myDisplayName)
    {
        if (!string.IsNullOrWhiteSpace(myDisplayName) && _userReactions.TryGetValue(myDisplayName, out var rx))
            return rx;
        if (_userReactions.TryGetValue("me", out var myRx))
            return myRx;
        if (_userReactions.TryGetValue("my", out var myRx2))
            return myRx2;
        return null;
    }

    public void UpdateReactionGroups(string myDisplayName = "")
    {
        void DoUpdate()
        {
            // Backward compatibility fallback
            if (_userReactions.Count == 0 && !string.IsNullOrWhiteSpace(_reaction))
            {
                _userReactions[_reactionAuthor ?? "me"] = _reaction;
            }

            var groups = _userReactions
                .GroupBy(kv => kv.Value)
                .OrderByDescending(g => g.Count())
                .ToList();

            // Update legacy properties
            _reaction = _userReactions.Values.FirstOrDefault();
            _reactionAuthor = _userReactions.Keys.FirstOrDefault();

            ReactionGroups.Clear();
            foreach (var g in groups)
            {
                var group = new ReactionGroup
                {
                    Emoji = g.Key,
                    Count = g.Count(),
                    IsSelectedByMe = g.Any(kv => IsAuthorMe(kv.Key, myDisplayName)),
                    Tooltip = string.Join(", ", g.Select(kv => kv.Key))
                };
                foreach (var author in g.Select(kv => kv.Key))
                {
                    group.Authors.Add(author);
                }
                ReactionGroups.Add(group);
            }

            OnPropertyChanged(nameof(Reaction));
            OnPropertyChanged(nameof(ReactionAuthor));
            OnPropertyChanged(nameof(HasReaction));
            OnPropertyChanged(nameof(HasReactions));
        }

        if (System.Windows.Application.Current?.Dispatcher != null && !System.Windows.Application.Current.Dispatcher.CheckAccess())
        {
            System.Windows.Application.Current.Dispatcher.Invoke(DoUpdate);
        }
        else
        {
            DoUpdate();
        }
    }

    private static bool IsAuthorMe(string author, string myDisplayName)
    {
        if (string.IsNullOrWhiteSpace(author)) return true;
        if (author.Equals("me", StringComparison.OrdinalIgnoreCase) || author.Equals("my", StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrWhiteSpace(myDisplayName) && author.Equals(myDisplayName, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // Reaction support (0x0D TYPE_REACTION legacy accessors)
    public string? Reaction
    {
        get => _reaction;
        set
        {
            if (SetField(ref _reaction, value))
            {
                OnPropertyChanged(nameof(HasReaction));
            }
        }
    }

    public string? ReactionAuthor
    {
        get => _reactionAuthor;
        set => SetField(ref _reactionAuthor, value);
    }

    [JsonIgnore]
    public bool HasReaction => HasReactions || !string.IsNullOrWhiteSpace(_reaction);

    // Video Notes (Кружки)
    public bool IsVideoNote
    {
        get => _isVideoNote;
        set
        {
            if (SetField(ref _isVideoNote, value))
            {
                OnPropertyChanged(nameof(VideoNotePath));
            }
        }
    }

    [JsonIgnore]
    public string? VideoNotePath => IsVideoNote ? FilePath : null;

    private int _videoNoteRadiusPercent = 50;
    public int VideoNoteRadiusPercent
    {
        get => _videoNoteRadiusPercent;
        set
        {
            if (SetField(ref _videoNoteRadiusPercent, value))
            {
                OnPropertyChanged(nameof(VideoNoteCornerRadius));
            }
        }
    }

    [JsonIgnore]
    public System.Windows.CornerRadius VideoNoteCornerRadius => new(95.0 * Math.Clamp(_videoNoteRadiusPercent, 0, 50) / 50.0);

    [JsonIgnore]
    public string StatusTick
    {
        get
        {
            if (!IsFromMe) return "";
            if (IsRead) return "✓✓";
            if (IsDelivered) return "✓";
            return "🕒";
        }
    }

    // Attachments
    private string? _filePath;
    public string? FilePath
    {
        get => _filePath;
        set
        {
            if (SetField(ref _filePath, value))
            {
                OnPropertyChanged(nameof(EffectiveFileName));
                OnPropertyChanged(nameof(HasAttachment));
                OnPropertyChanged(nameof(IsPhoto));
                OnPropertyChanged(nameof(IsSinglePhoto));
                OnPropertyChanged(nameof(IsVideo));
                OnPropertyChanged(nameof(IsSingleVideo));
                OnPropertyChanged(nameof(HasFileAttachmentCard));
                OnPropertyChanged(nameof(VideoNotePath));
                OnPropertyChanged(nameof(DisplayText));
                OnPropertyChanged(nameof(HasText));
                OnPropertyChanged(nameof(BubblePadding));
            }
        }
    }

    private string? _fileName;
    public string? FileName
    {
        get => _fileName;
        set
        {
            if (SetField(ref _fileName, value))
            {
                OnPropertyChanged(nameof(EffectiveFileName));
                OnPropertyChanged(nameof(HasAttachment));
                OnPropertyChanged(nameof(IsPhoto));
                OnPropertyChanged(nameof(IsSinglePhoto));
                OnPropertyChanged(nameof(IsVideo));
                OnPropertyChanged(nameof(IsSingleVideo));
                OnPropertyChanged(nameof(HasFileAttachmentCard));
                OnPropertyChanged(nameof(DisplayText));
                OnPropertyChanged(nameof(HasText));
                OnPropertyChanged(nameof(BubblePadding));
            }
        }
    }
    public long FileSizeBytes { get; set; }
    public string Duration { get; set; } = "0:00";

    private List<string> _collagePaths = new();
    public List<string> CollagePaths
    {
        get => _collagePaths;
        set
        {
            _collagePaths = value != null ? new List<string>(value) : new List<string>();
            RefreshCollageProperties();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCollage));
            OnPropertyChanged(nameof(IsSinglePhoto));
            OnPropertyChanged(nameof(BubblePadding));
            OnPropertyChanged(nameof(HasAttachment));
        }
    }

    [JsonIgnore]
    public bool IsCollage => _collagePaths != null && _collagePaths.Count > 1;

    [JsonIgnore]
    public ObservableCollection<CollageItem> CollageItems { get; } = new();

    public void AddCollagePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        _collagePaths ??= new List<string>();
        if (!_collagePaths.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            _collagePaths.Add(path);
        }
        RefreshCollageProperties();
        OnPropertyChanged(nameof(CollagePaths));
        OnPropertyChanged(nameof(IsCollage));
        OnPropertyChanged(nameof(IsSinglePhoto));
        OnPropertyChanged(nameof(BubblePadding));
        OnPropertyChanged(nameof(HasAttachment));
    }

    public void SetCollagePaths(IEnumerable<string> paths)
    {
        _collagePaths = paths != null ? new List<string>(paths) : new List<string>();
        RefreshCollageProperties();
        OnPropertyChanged(nameof(CollagePaths));
        OnPropertyChanged(nameof(IsCollage));
        OnPropertyChanged(nameof(IsSinglePhoto));
        OnPropertyChanged(nameof(BubblePadding));
        OnPropertyChanged(nameof(HasAttachment));
    }

    public void RefreshCollageProperties()
    {
        void DoRefresh()
        {
            CollageItems.Clear();
            if (_collagePaths == null || _collagePaths.Count <= 1)
            {
                OnPropertyChanged(nameof(IsCollage));
                OnPropertyChanged(nameof(IsSinglePhoto));
                OnPropertyChanged(nameof(BubblePadding));
                return;
            }

            int count = _collagePaths.Count;

            if (count == 2)
            {
                for (int i = 0; i < 2; i++)
                {
                    string p = _collagePaths[i];
                    CollageItems.Add(new CollageItem
                    {
                        FilePath = p,
                        Index = i,
                        TotalCount = count,
                        IsVideo = IsVideoFile(p),
                        Column = i,
                        Row = 0,
                        ColumnSpan = 1,
                        RowSpan = 1,
                        ItemHeight = 150.0
                    });
                }
            }
            else if (count == 3)
            {
                string p0 = _collagePaths[0];
                CollageItems.Add(new CollageItem
                {
                    FilePath = p0,
                    Index = 0,
                    TotalCount = count,
                    IsVideo = IsVideoFile(p0),
                    Column = 0,
                    Row = 0,
                    ColumnSpan = 2,
                    RowSpan = 1,
                    ItemHeight = 150.0
                });

                for (int i = 1; i < 3; i++)
                {
                    string p = _collagePaths[i];
                    CollageItems.Add(new CollageItem
                    {
                        FilePath = p,
                        Index = i,
                        TotalCount = count,
                        IsVideo = IsVideoFile(p),
                        Column = i - 1,
                        Row = 1,
                        ColumnSpan = 1,
                        RowSpan = 1,
                        ItemHeight = 110.0
                    });
                }
            }
            else
            {
                int visibleCount = Math.Min(4, count);
                for (int i = 0; i < visibleCount; i++)
                {
                    string p = _collagePaths[i];
                    bool isLastAndOverflow = (i == 3 && count > 4);
                    CollageItems.Add(new CollageItem
                    {
                        FilePath = p,
                        Index = i,
                        TotalCount = count,
                        IsVideo = IsVideoFile(p),
                        Column = i % 2,
                        Row = i / 2,
                        ColumnSpan = 1,
                        RowSpan = 1,
                        ItemHeight = 115.0,
                        HasRemainingOverlay = isLastAndOverflow,
                        RemainingText = isLastAndOverflow ? $"+{count - 3}" : string.Empty
                    });
                }
            }

            OnPropertyChanged(nameof(IsCollage));
            OnPropertyChanged(nameof(IsSinglePhoto));
            OnPropertyChanged(nameof(BubblePadding));
        }

        if (System.Windows.Application.Current?.Dispatcher != null && !System.Windows.Application.Current.Dispatcher.CheckAccess())
        {
            System.Windows.Application.Current.Dispatcher.Invoke(DoRefresh);
        }
        else
        {
            DoRefresh();
        }
    }

    private static bool IsVideoFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return ext is ".mp4" or ".mov" or ".mkv" or ".webm" or ".avi" or ".3gp";
    }

    [JsonIgnore]
    public string FormattedFileSize
    {
        get
        {
            if (FileSizeBytes <= 0) return "";
            if (FileSizeBytes < 1024) return $"{FileSizeBytes} B";
            if (FileSizeBytes < 1024 * 1024) return $"{FileSizeBytes / 1024.0:F1} KB";
            return $"{FileSizeBytes / (1024.0 * 1024.0):F1} MB";
        }
    }

    [JsonIgnore]
    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (SetField(ref _isPlaying, value))
            {
                OnPropertyChanged(nameof(DisplayPlayTime));
            }
        }
    }

    [JsonIgnore]
    public double PlaybackProgress
    {
        get => _playbackProgress;
        set => SetField(ref _playbackProgress, value);
    }

    [JsonIgnore]
    public bool IsTransferring
    {
        get => _isTransferring;
        set
        {
            if (SetField(ref _isTransferring, value))
            {
                OnPropertyChanged(nameof(DisplayPlayTime));
            }
        }
    }

    [JsonIgnore]
    public double TransferProgress
    {
        get => _transferProgress;
        set
        {
            if (SetField(ref _transferProgress, value))
            {
                OnPropertyChanged(nameof(TransferProgressText));
                OnPropertyChanged(nameof(DisplayPlayTime));
            }
        }
    }

    [JsonIgnore]
    public string TransferSpeedText
    {
        get => _transferSpeedText;
        set
        {
            if (SetField(ref _transferSpeedText, value))
            {
                OnPropertyChanged(nameof(DisplayPlayTime));
            }
        }
    }

    [JsonIgnore]
    public string TransferProgressText => $"{Math.Clamp((int)TransferProgress, 0, 100)}%";

    [JsonIgnore]
    public string CurrentPlayTime
    {
        get => _currentPlayTime;
        set
        {
            if (SetField(ref _currentPlayTime, value))
            {
                OnPropertyChanged(nameof(DisplayPlayTime));
            }
        }
    }

    [JsonIgnore]
    public string DisplayPlayTime => IsTransferring
        ? $"{Math.Clamp((int)TransferProgress, 0, 100)}% ({TransferSpeedText})"
        : (IsPlaying ? CurrentPlayTime : (string.IsNullOrWhiteSpace(Duration) ? "0:00" : Duration));

    [JsonIgnore]
    public double PlaybackSpeed
    {
        get => _playbackSpeed;
        set
        {
            if (SetField(ref _playbackSpeed, value))
            {
                OnPropertyChanged(nameof(SpeedText));
            }
        }
    }

    [JsonIgnore]
    public string SpeedText => PlaybackSpeed switch
    {
        >= 1.95 => "2x",
        >= 1.45 => "1.5x",
        _ => "1x"
    };

    [JsonIgnore]
    public double[] Waveform
    {
        get => _waveform ??= GenerateWaveform(Id);
        set => SetField(ref _waveform, value);
    }

    public static double[] GenerateWaveform(string? seed)
    {
        int hash = string.IsNullOrEmpty(seed) ? 42 : Math.Abs(seed.GetHashCode());
        var rng = new Random(hash);
        var bars = new double[30];
        double prev = 0.35;
        for (int i = 0; i < bars.Length; i++)
        {
            double envelope = Math.Sin(Math.PI * (i + 1) / (bars.Length + 1));
            double target = 0.15 + (rng.NextDouble() * 0.70 + 0.15) * Math.Pow(envelope, 0.45);
            prev = (prev * 0.35) + (target * 0.65);
            bars[i] = Math.Clamp(prev, 0.15, 1.0);
        }
        return bars;
    }

    [JsonIgnore]
    public bool IsVideoPlaying
    {
        get => _isVideoPlaying;
        set => SetField(ref _isVideoPlaying, value);
    }

    [JsonIgnore]
    public bool IsVideoMuted
    {
        get => _isVideoMuted;
        set => SetField(ref _isVideoMuted, value);
    }

    [JsonIgnore]
    public double VideoSpeed
    {
        get => _videoSpeed;
        set
        {
            if (SetField(ref _videoSpeed, value))
            {
                OnPropertyChanged(nameof(VideoSpeedText));
            }
        }
    }

    [JsonIgnore]
    public string VideoSpeedText => VideoSpeed switch
    {
        >= 1.95 => "2x",
        >= 1.45 => "1.5x",
        _ => "1x"
    };

    // Reply context
    public string? ReplyToId { get; set; }
    public string? ReplyToSender { get; set; }
    public string? ReplyToText { get; set; }

    [JsonIgnore]
    public bool HasReply => !string.IsNullOrEmpty(ReplyToId);



    [JsonIgnore]
    public string EffectiveFileName => !string.IsNullOrEmpty(FileName) ? FileName : (!string.IsNullOrEmpty(FilePath) ? System.IO.Path.GetFileName(FilePath) : "");

    [JsonIgnore]
    public bool HasAttachment => !string.IsNullOrEmpty(FilePath) || !string.IsNullOrEmpty(FileName) || (CollagePaths != null && CollagePaths.Count > 0);

    [JsonIgnore]
    public bool IsSingleVideo => IsVideo && !IsVideoNote && !IsCollage && !string.IsNullOrEmpty(FilePath) && System.IO.File.Exists(FilePath);

    [JsonIgnore]
    public Thickness BubblePadding
    {
        get
        {
            if (IsSinglePhoto || IsSingleVideo || IsCollage)
                return new Thickness(3, 3, 3, 4);
            if (IsEmojiOnly)
                return new Thickness(10, 6, 10, 6);
            return new Thickness(12, 8, 12, 8);
        }
    }

    [JsonIgnore]
    private PrimeDesktop.Services.LinkPreviewData? _linkPreview;

    [JsonIgnore]
    public PrimeDesktop.Services.LinkPreviewData? LinkPreview
    {
        get => _linkPreview;
        set
        {
            if (SetField(ref _linkPreview, value))
            {
                OnPropertyChanged(nameof(HasLinkPreview));
            }
        }
    }

    [JsonIgnore]
    public bool HasLinkPreview => LinkPreview != null && !string.IsNullOrWhiteSpace(LinkPreview.Title);

    [JsonIgnore]
    private bool _showDateHeader;

    [JsonIgnore]
    public bool ShowDateHeader
    {
        get => _showDateHeader;
        set => SetField(ref _showDateHeader, value);
    }

    [JsonIgnore]
    private bool _isFirstMessageInChat;

    [JsonIgnore]
    public bool IsFirstMessageInChat
    {
        get => _isFirstMessageInChat;
        set => SetField(ref _isFirstMessageInChat, value);
    }

    [JsonIgnore]
    private bool _isLastMessageInChat;

    [JsonIgnore]
    public bool IsLastMessageInChat
    {
        get => _isLastMessageInChat;
        set => SetField(ref _isLastMessageInChat, value);
    }

    [JsonIgnore]
    public DateTime DateTimeLocal
    {
        get
        {
            try
            {
                long ts = Timestamp;
                if (ts <= 0) return DateTime.Now;
                if (ts < 100000000000L) ts *= 1000L;
                return DateTimeOffset.FromUnixTimeMilliseconds(ts).LocalDateTime;
            }
            catch
            {
                return DateTime.Now;
            }
        }
    }

    [JsonIgnore]
    private string _dateHeaderText = string.Empty;

    [JsonIgnore]
    public string DateHeaderText
    {
        get => _dateHeaderText;
        set => SetField(ref _dateHeaderText, value);
    }

    public static string FormatDateHeader(DateTime date)
    {
        DateTime today = DateTime.Today;
        if (date.Date == today) return "Сегодня";
        if (date.Date == today.AddDays(-1)) return "Вчера";
        if (date.Year == today.Year)
            return date.ToString("d MMMM", new System.Globalization.CultureInfo("ru-RU"));
        return date.ToString("d MMMM yyyy", new System.Globalization.CultureInfo("ru-RU"));
    }

    public void TryLoadLinkPreview()
    {
        string? url = PrimeDesktop.Services.LinkPreviewService.ExtractFirstUrl(_text);
        if (!string.IsNullOrEmpty(url))
        {
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                var preview = await PrimeDesktop.Services.LinkPreviewService.FetchPreviewAsync(url);
                if (preview != null)
                {
                    System.Windows.Application.Current?.Dispatcher?.Invoke(() =>
                    {
                        LinkPreview = preview;
                    });
                }
            });
        }
    }

    [JsonIgnore]
    public bool IsRich => !string.IsNullOrEmpty(_text) && _text.StartsWith("[RICH]", StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string RichRawHtml => IsRich ? (_text.Length > 6 ? _text.Substring(6) : string.Empty) : string.Empty;

    [JsonIgnore]
    public string DisplayText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_text)) return string.Empty;
            if (IsRich)
            {
                return CleanRichHtml(_text);
            }
            if (HasAttachment || IsVoice || IsVideoNote)
            {
                string t = _text.Trim();
                if (IsRedundantAttachmentText(t))
                    return string.Empty;
            }
            return _text;
        }
    }

    public static string CleanRichHtml(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string content = raw;
        if (content.StartsWith("[RICH]", StringComparison.OrdinalIgnoreCase))
        {
            content = content.Length > 6 ? content.Substring(6) : string.Empty;
        }

        try
        {
            content = System.Text.RegularExpressions.Regex.Replace(content, @"<h[1-3][^>]*>(.*?)</h[1-3]>", "\n📌 $1\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
            content = System.Text.RegularExpressions.Regex.Replace(content, @"<h[4-6][^>]*>(.*?)</h[4-6]>", "\n🔹 $1\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
            content = System.Text.RegularExpressions.Regex.Replace(content, @"<blockquote[^>]*>(.*?)</blockquote>", "\n▍ $1\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
            content = System.Text.RegularExpressions.Regex.Replace(content, @"<li[^>]*>(.*?)</li>", "\n• $1", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
            content = System.Text.RegularExpressions.Regex.Replace(content, @"<(br|p|div|tr)\s*/?>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            content = System.Text.RegularExpressions.Regex.Replace(content, @"</(td|th)>", "  │  ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            content = System.Text.RegularExpressions.Regex.Replace(content, @"<[^>]+>", string.Empty);
            content = System.Net.WebUtility.HtmlDecode(content);
            content = System.Text.RegularExpressions.Regex.Replace(content, @"\n{3,}", "\n\n");
            return content.Trim();
        }
        catch
        {
            return content.Trim();
        }
    }

    private bool IsRedundantAttachmentText(string t)
    {
        if (string.IsNullOrWhiteSpace(t)) return true;

        if (!string.IsNullOrEmpty(FileName) && string.Equals(t, FileName.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(EffectiveFileName) && string.Equals(t, EffectiveFileName.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(FilePath) && string.Equals(t, System.IO.Path.GetFileName(FilePath).Trim(), StringComparison.OrdinalIgnoreCase)) return true;

        string lower = t.ToLowerInvariant();
        if (lower == "📷 фото" || lower == "📷 фотография" || lower == "фото" || lower == "фотография" || lower == "photo" ||
            lower == "🎥 видео" || lower == "видео" || lower == "video" ||
            lower == "📎 файл" || lower == "файл" || lower == "file" || lower == "документ" ||
            lower == "медиа" || lower == "media" ||
            lower == "🎤 голосовое сообщение" || lower == "голосовое сообщение" || lower == "голосовое" ||
            lower == "📹 видеосообщение" || lower == "видеосообщение" ||
            lower == "👾 gif-анимация" || lower == "gif-анимация" || lower == "gif" ||
            lower == "🎵 аудио" || lower == "🎵 музыка" || lower == "аудио" || lower == "музыка")
        {
            return true;
        }

        if (!string.IsNullOrEmpty(FileName))
        {
            string fn = FileName.Trim();
            if (t.EndsWith(fn, StringComparison.OrdinalIgnoreCase))
            {
                string prefix = t.Substring(0, t.Length - fn.Length).Trim();
                if (prefix == "📷" || prefix == "🎥" || prefix == "📎" || prefix == "🎵" || prefix == "📹" || prefix == "👾" || string.IsNullOrEmpty(prefix))
                    return true;
            }
        }
        if (!string.IsNullOrEmpty(EffectiveFileName))
        {
            string fn = EffectiveFileName.Trim();
            if (t.EndsWith(fn, StringComparison.OrdinalIgnoreCase))
            {
                string prefix = t.Substring(0, t.Length - fn.Length).Trim();
                if (prefix == "📷" || prefix == "🎥" || prefix == "📎" || prefix == "🎵" || prefix == "📹" || prefix == "👾" || string.IsNullOrEmpty(prefix))
                    return true;
            }
        }

        return false;
    }

    [JsonIgnore]
    public bool HasText => !string.IsNullOrWhiteSpace(DisplayText);

    [JsonIgnore]
    public bool HasRegularText => !IsChecklist && HasText;

    private bool _isChecklist;
    [JsonIgnore]
    public bool IsChecklist
    {
        get => _isChecklist;
        private set
        {
            if (SetField(ref _isChecklist, value))
            {
                OnPropertyChanged(nameof(HasRegularText));
            }
        }
    }

    private string _checklistTitle = string.Empty;
    [JsonIgnore]
    public string ChecklistTitle
    {
        get => _checklistTitle;
        private set
        {
            if (SetField(ref _checklistTitle, value))
            {
                OnPropertyChanged(nameof(HasChecklistTitle));
            }
        }
    }

    [JsonIgnore]
    public bool HasChecklistTitle => !string.IsNullOrWhiteSpace(_checklistTitle);

    [JsonIgnore]
    public ObservableCollection<ChecklistItemModel> ChecklistItems { get; } = new();

    [JsonIgnore]
    public string ChecklistProgressText
    {
        get
        {
            int total = ChecklistItems.Count;
            if (total == 0) return string.Empty;
            int done = ChecklistItems.Count(i => i.IsChecked);
            return $"{done} / {total}";
        }
    }

    [JsonIgnore]
    public double ChecklistProgressRatio
    {
        get
        {
            int total = ChecklistItems.Count;
            if (total == 0) return 0;
            return (double)ChecklistItems.Count(i => i.IsChecked) / total;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex ChecklistLineRegex =
        new(@"^\s*(?:[-*]\s*)?(?:\[([ xX✓✔])\]\s*|([☐☑✓✔])\s+)(.+)$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex ChecklistMetaPrefixRegex =
        new(@"^(?:\[(?:LIST_STYLE|COLOR):[^\]]*\]\s*)+", System.Text.RegularExpressions.RegexOptions.Compiled);

    public void RefreshChecklist()
    {
        ChecklistItems.Clear();
        string raw = DisplayText ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || IsRich)
        {
            IsChecklist = false;
            ChecklistTitle = string.Empty;
            return;
        }

        string clean = ChecklistMetaPrefixRegex.Replace(raw, string.Empty);
        var lines = clean.Replace("\r\n", "\n").Split('\n');
        var parsed = new List<ChecklistItemModel>();
        string? title = null;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            var match = ChecklistLineRegex.Match(line);
            if (match.Success)
            {
                string mark = !string.IsNullOrEmpty(match.Groups[1].Value) ? match.Groups[1].Value : match.Groups[2].Value;
                bool isChecked = mark == "x" || mark == "X" || mark == "✓" || mark == "✔" || mark == "☑";
                parsed.Add(new ChecklistItemModel
                {
                    LineIndex = i,
                    IsChecked = isChecked,
                    Text = match.Groups[3].Value.Trim(),
                    ParentMessage = this
                });
            }
            else if (parsed.Count == 0 && title == null && !string.IsNullOrWhiteSpace(line))
            {
                title = line.Trim();
            }
        }

        if (parsed.Count == 0)
        {
            IsChecklist = false;
            ChecklistTitle = string.Empty;
            return;
        }

        foreach (var item in parsed)
        {
            ChecklistItems.Add(item);
        }
        ChecklistTitle = title ?? string.Empty;
        IsChecklist = true;
        OnPropertyChanged(nameof(ChecklistProgressText));
        OnPropertyChanged(nameof(ChecklistProgressRatio));
    }

    public string ToggleChecklistLine(int lineIndex)
    {
        string raw = _text ?? string.Empty;
        var lines = raw.Replace("\r\n", "\n").Split('\n');
        string prefix = string.Empty;
        if (lines.Length > 0)
        {
            var m = ChecklistMetaPrefixRegex.Match(lines[0]);
            if (m.Success)
            {
                prefix = m.Value;
                lines[0] = lines[0].Substring(prefix.Length);
            }
        }

        if (lineIndex >= 0 && lineIndex < lines.Length)
        {
            var match = ChecklistLineRegex.Match(lines[lineIndex]);
            if (match.Success)
            {
                string mark = !string.IsNullOrEmpty(match.Groups[1].Value) ? match.Groups[1].Value : match.Groups[2].Value;
                bool wasChecked = mark == "x" || mark == "X" || mark == "✓" || mark == "✔" || mark == "☑";
                string itemText = match.Groups[3].Value.Trim();
                lines[lineIndex] = $"- [{(wasChecked ? " " : "x")}] {itemText}";
            }
        }

        if (!string.IsNullOrEmpty(prefix) && lines.Length > 0)
        {
            lines[0] = prefix + lines[0];
        }
        return string.Join("\n", lines);
    }

    [JsonIgnore]
    public bool IsEmojiOnly => IsEmojiOnlyString(DisplayText, out _);

    [JsonIgnore]
    public double MessageFontSize
    {
        get
        {
            if (IsEmojiOnlyString(DisplayText, out int count))
            {
                return count switch
                {
                    1 => 36.0,
                    2 => 30.0,
                    _ => 26.0
                };
            }
            return 13.0;
        }
    }

    public static bool IsEmojiOnlyString(string text, out int count)
    {
        count = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string trimmed = text.Trim();
        if (trimmed.Length == 0) return false;

        var matches = Emoji.Wpf.EmojiData.MatchOne.Matches(trimmed);
        if (matches.Count == 0 || matches.Count > 4) return false;

        int totalMatchLength = 0;
        foreach (System.Text.RegularExpressions.Match m in matches)
        {
            totalMatchLength += m.Length;
        }

        int nonWhitespace = 0;
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (!char.IsWhiteSpace(trimmed[i])) nonWhitespace++;
        }

        if (nonWhitespace == totalMatchLength)
        {
            count = matches.Count;
            return true;
        }

        return false;
    }

    [JsonIgnore]
    public bool IsPhoto => Type == PacketType.Photo || (HasAttachment && !string.IsNullOrEmpty(EffectiveFileName) &&
                           (EffectiveFileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)));

    [JsonIgnore]
    public bool IsSinglePhoto => IsPhoto && !IsCollage;

    [JsonIgnore]
    public bool IsVoice => Type == PacketType.Voice || (HasAttachment && !string.IsNullOrEmpty(EffectiveFileName) &&
                           (EffectiveFileName.StartsWith("voice_", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.StartsWith("rec_voice_", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".opus", StringComparison.OrdinalIgnoreCase) ||
                            Text == "Голосовое сообщение"));

    [JsonIgnore]
    public bool IsMusic => !IsVoice && HasAttachment && !string.IsNullOrEmpty(EffectiveFileName) &&
                           (EffectiveFileName.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".aac", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".wma", StringComparison.OrdinalIgnoreCase));

    [JsonIgnore]
    public string AudioDisplayName
    {
        get
        {
            if (IsVoice) return "Голосовое сообщение";
            if (!string.IsNullOrEmpty(FileName)) return FileName;
            if (!string.IsNullOrEmpty(EffectiveFileName)) return EffectiveFileName;
            return "Аудиозапись";
        }
    }

    [JsonIgnore]
    public bool IsVideo => !IsVideoNote && HasAttachment && !string.IsNullOrEmpty(EffectiveFileName) &&
                           (EffectiveFileName.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".mov", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".avi", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".webm", StringComparison.OrdinalIgnoreCase) ||
                            EffectiveFileName.EndsWith(".3gp", StringComparison.OrdinalIgnoreCase));

    [JsonIgnore]
    public string FileIcon => IsVideo ? "🎥" : (IsMusic ? "🎵" : "📎");

    [JsonIgnore]
    public bool IsFile => !IsPhoto && !IsVideo && !IsVideoNote && !IsVoice && !IsMusic && (Type == PacketType.File || HasAttachment);

    [JsonIgnore]
    public bool HasFileAttachmentCard => IsFile || IsMusic || (IsVideo && !IsSingleVideo);

    public ChatMessage CloneSnapshot()
    {
        var clone = new ChatMessage
        {
            Id = this.Id,
            Sender = this.Sender,
            Timestamp = this.Timestamp,
            FormattedTime = this.FormattedTime,
            IsFromMe = this.IsFromMe,
            Type = this.Type,
            Text = this.Text,
            IsDelivered = this.IsDelivered,
            IsRead = this.IsRead,
            IsEdited = this.IsEdited,
            FilePath = this.FilePath,
            FileName = this.FileName,
            FileSizeBytes = this.FileSizeBytes,
            Duration = this.Duration,
            ReplyToId = this.ReplyToId,
            ReplyToSender = this.ReplyToSender,
            ReplyToText = this.ReplyToText,
            IsVideoNote = this.IsVideoNote,
            VideoNoteRadiusPercent = this.VideoNoteRadiusPercent,
            Reaction = this.Reaction,
            ReactionAuthor = this.ReactionAuthor
        };

        if (this.CollagePaths != null && this.CollagePaths.Count > 0)
        {
            clone.CollagePaths = new List<string>(this.CollagePaths);
        }

        if (this.UserReactions != null && this.UserReactions.Count > 0)
        {
            clone.UserReactions = new Dictionary<string, string>(this.UserReactions, StringComparer.OrdinalIgnoreCase);
        }

        return clone;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public class ChecklistItemModel : INotifyPropertyChanged
{
    private bool _isChecked;
    public int LineIndex { get; set; }
    public string Text { get; set; } = string.Empty;
    [JsonIgnore]
    public ChatMessage? ParentMessage { get; set; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked != value)
            {
                _isChecked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
