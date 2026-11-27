using System.Globalization;
using System.Numerics;
using ImGuiNET;

namespace FinBud;

/// <summary>
/// The Receipt window: one receipt at a time from a queue (File > Attach receipts..., the watched folder, or a
/// breakdown row's "Receipt..."). Shows the image, editable Store/Date/Total read by OCR, suggested transactions,
/// a "search all" list, Notes, and Save / Skip. Also the image picker for File > Attach receipts....
/// </summary>
public static class ReceiptWindow
{
    public static bool IsActive;

    /// <summary>Set by the host: make a texture from decoded RGBA pixels (Zero on failure), free one, and the
    /// renderer's largest texture side (previews bigger than this are shrunk; saved PNGs never are).</summary>
    public static Func<PreviewPixels, nint>? TextureCreator;
    public static int MaxTextureSize = 8192;
    public static Action<nint>? TextureFreer;

    public static IReceiptOcr Ocr = new TesseractOcr();

    private sealed class Item
    {
        public string? ImagePath;
        /// <summary>Set when opened from a breakdown row: the receipt belongs to this transaction.</summary>
        public int? ForTransaction;
    }

    private static readonly Queue<Item> _queue = new();
    private static Item? _current;
    private static int _shownCount;   // items opened in this batch, for "Receipt 2 of 3"

    // current item state
    private static Task<OcrResult>? _ocrTask;
    private static string _ocrText = "", _ocrError = "";
    private static string _store = "", _date = "", _total = "", _notes = "", _search = "";
    private static int? _selected;
    private static List<RawTransactions> _suggested = new();
    private static string _suggestKey = "";
    private static string _message = "";
    private static nint _texture;
    private static Vector2 _textureSize;
    private static string? _textureFor;
    private static Task<PreviewPixels?>? _previewTask;
    private static Task<PreparedImage>? _saveTask;
    private static (Item Item, int Id, ReceiptRecord Record)? _pendingSave;
    private static readonly System.Diagnostics.Stopwatch _saveTimer = new();
    /// <summary>Give up waiting for a conversion after this long and link the original instead.</summary>
    private static readonly TimeSpan SaveTimeout = TimeSpan.FromSeconds(30);

    private const string DateFormat = "dd/MM/yyyy";

    public static string Status { get; private set; } = "";
    public static void ClearStatus() => Status = "";

    // ---------- queueing ----------

    public static void QueueImages(IEnumerable<string> paths)
    {
        foreach (var p in paths)
            _queue.Enqueue(new Item { ImagePath = Path.GetFullPath(p) });
        StartNextIfIdle();
    }

    /// <summary>"Receipt..." on a row: edit its receipt, or start a notes-only one.</summary>
    public static void OpenForTransaction(int id)
    {
        _queue.Clear();
        _shownCount = 0;
        Begin(new Item { ImagePath = Receipts.Get(id)?.ImagePath, ForTransaction = id });
    }

    /// <summary>Queue new images from the watched folder. Quiet when nothing is set or new unless <paramref name="report"/>.</summary>
    public static void CheckWatchedFolder(bool report)
    {
        var found = Receipts.NewImagesInWatchedFolder(out var error);
        var queued = _queue.Select(i => i.ImagePath).Append(_current?.ImagePath).ToHashSet();
        found = found.Where(p => !queued.Contains(p)).ToList();
        if (error != "")
            Status = error;
        else if (Receipts.WatchedFolder == "")
            Status = report ? "No receipt folder is set (File > Attach receipts... > Watch this folder)." : "";
        else
            Status = report || found.Count > 0 ? $"{found.Count} new receipt image(s) in {Receipts.WatchedFolder}." : "";
        if (found.Count > 0)
            QueueImages(found);
    }

    private static void StartNextIfIdle()
    {
        if (_current == null && _queue.Count > 0)
            Begin(_queue.Dequeue());
    }

    private static void Begin(Item item)
    {
        _current = item;
        _shownCount++;
        IsActive = true;
        _ocrText = _ocrError = _message = _search = "";
        _store = _date = _total = _notes = "";
        _selected = item.ForTransaction;
        _suggestKey = "\u0001";   // force a refresh
        _ocrTask = null;
        var existing = item.ForTransaction is { } id ? Receipts.Get(id) : null;
        if (existing != null)
        {
            _store = existing.Store ?? "";
            _date = existing.Date?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? "";
            _total = existing.Total?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
            _notes = existing.Notes;
            _ocrText = existing.OcrText;
        }
        else if (item.ImagePath != null)
        {
            var ocr = Ocr;
            string path = item.ImagePath;
            _ocrTask = Task.Run(() => ocr.Read(path));   // up to 30 s; the window says "Reading..."
        }
    }

    private static void Finish()
    {
        _current = null;
        _ocrTask = null;
        _saveTask = null;
        _pendingSave = null;
        StartNextIfIdle();
        if (_current == null)
        {
            IsActive = false;
            _shownCount = 0;
            FreeImage();
        }
    }

    // ---------- image ----------

    // Textures dropped during a frame are destroyed at the start of the next one: this frame's draw list may still use them.
    private static readonly List<nint> _texturesToFree = new();

    /// <summary>Drop the preview texture (destroyed next frame, or now when <paramref name="now"/>, e.g. on shutdown).</summary>
    public static void FreeImage(bool now = false)
    {
        if (_texture != IntPtr.Zero)
            _texturesToFree.Add(_texture);
        _texture = IntPtr.Zero;
        _textureFor = null;
        _previewTask = null;   // a load still running is simply ignored when it finishes
        if (now)
            FreePendingTextures();
    }

    private static void FreePendingTextures()
    {
        foreach (var tex in _texturesToFree)
            TextureFreer?.Invoke(tex);
        _texturesToFree.Clear();
    }

    private static void EnsureImage(string? path)
    {
        if (path == _textureFor)
            return;
        FreeImage();
        _textureFor = path;
        // Decode on a background thread; the texture is made in the frame once the pixels are ready.
        // Previews are for PNG (and BMP before it is converted on save); a JPEG shows the fallback text until saved.
        if (path != null && TextureCreator != null && File.Exists(path) && (ReceiptImages.IsPng(path) || Path.GetExtension(path).Equals(".bmp", StringComparison.OrdinalIgnoreCase)))
        {
            int max = MaxTextureSize;
            _previewTask = Task.Run(() => ReceiptImages.LoadPreview(path, max));
        }
    }

    private static void CollectPreview()
    {
        if (_previewTask is not { IsCompleted: true } task)
            return;
        _previewTask = null;
        if (task.Result is { } pixels && TextureCreator != null)
        {
            _texture = TextureCreator(pixels);
            _textureSize = new Vector2(pixels.Width, pixels.Height);
        }
    }

    private static unsafe ImTextureRef TextureRef(nint texture) => new() { _TexData = null, _TexID = texture };

    // ---------- parsing the edited fields ----------

    private static DateTime? ParsedDate() =>
        DateTime.TryParseExact(_date.Trim(), new[] { "d/M/yyyy", "dd/MM/yyyy", "yyyy-MM-dd" }, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var d) ? d : null;

    private static decimal? ParsedTotal() =>
        decimal.TryParse(_total.Trim().TrimStart('$').Replace(",", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var t) && t > 0
            ? t : null;

    private static HashSet<int> LinkedElsewhere()
    {
        var ids = Receipts.LinkedIds();
        if (_current?.ForTransaction is { } own)
            ids.Remove(own);
        return ids;
    }

    private static void RefreshSuggestions()
    {
        string key = $"{_date}|{_total}|{_store}|{DatabaseClass.RawTransactions.Count}|{Receipts.All.Count}";
        if (key == _suggestKey)
            return;
        bool first = _suggestKey == "\u0001";
        _suggestKey = key;
        _suggested = ReceiptMatcher.Candidates(ParsedDate(), ParsedTotal(), _store, DatabaseClass.RawTransactions.Values, LinkedElsewhere());
        // Preselect the best suggestion unless the user picked something that is still valid.
        if (_current?.ForTransaction == null && (first || _selected == null || !DatabaseClass.RawTransactions.ContainsKey(_selected.Value)))
            _selected = _suggested.Count > 0 ? _suggested[0].UniqueID : null;
    }

    // ---------- drawing ----------

    public static void Display()
    {
        FreePendingTextures();
        DisplayPicker();
        if (!IsActive || _current == null)
            return;
        var item = _current;

        if (_ocrTask is { IsCompleted: true } done)
        {
            var result = done.Result;
            _ocrTask = null;
            _ocrText = result.Text;
            _ocrError = result.Error;
            var parsed = ReceiptParser.Parse(result.Text, DateTime.Today);
            _store = parsed.Store ?? "";
            _date = parsed.Date?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? "";
            _total = parsed.Total?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";
            _search = _total;
            _suggestKey = "\u0001";
        }

        ImGui.SetNextWindowSize(new Vector2(900, 620), ImGuiCond.FirstUseEver);
        bool open = true;
        if (ImGui.Begin("Receipt###receiptWindow", ref open))
        {
            int total = _shownCount + _queue.Count;
            if (total > 1)
                ImGui.TextDisabled($"Receipt {_shownCount} of {total}");

            // Left: the image (or just its path).
            ImGui.BeginChild("##receiptImage", new Vector2(320, -ImGui.GetFrameHeightWithSpacing() * 1.5f), ImGuiChildFlags.Borders);
            if (item.ImagePath == null)
                ImGui.TextDisabled("No image (notes only).");
            else
            {
                EnsureImage(item.ImagePath);
                CollectPreview();
                ImGui.TextWrapped(item.ImagePath);
                if (!File.Exists(item.ImagePath))
                    ImGui.TextColored(new Vector4(1, 0.75f, 0.2f, 1), "The image isn't there any more.");
                else if (_previewTask != null)
                    ImGui.TextDisabled("Loading preview...");
                else if (_texture != IntPtr.Zero && _textureSize.X > 0)
                {
                    float w = ImGui.GetContentRegionAvail().X;
                    float scale = Math.Min(1f, w / _textureSize.X);
                    ImGui.Image(TextureRef(_texture), _textureSize * scale);
                }
                else
                    ImGui.TextDisabled("(preview shows PNG and BMP images only)");
            }
            ImGui.EndChild();
            ImGui.SameLine();

            // Right: fields, matches, notes.
            ImGui.BeginChild("##receiptFields", new Vector2(0, -ImGui.GetFrameHeightWithSpacing() * 1.5f));
            if (_ocrTask != null)
                ImGui.TextDisabled("Reading the receipt...");
            else if (_ocrError != "")
                ImGui.TextColored(new Vector4(1, 0.6f, 0.4f, 1), _ocrError + " (you can type the details in)");
            if (_ocrText != "" && ImGui.IsItemHovered())
                ImGui.SetTooltip(_ocrText);

            ImGui.BeginDisabled(_ocrTask != null);
            ImGui.SetNextItemWidth(260);
            ImGui.InputText("Store", ref _store, 128);
            ImGui.SetNextItemWidth(120);
            ImGui.InputTextWithHint("Date", "dd/mm/yyyy", ref _date, 32);
            if (_date.Trim() != "" && ParsedDate() == null)
            {
                ImGui.SameLine();
                ImGui.TextColored(new Vector4(1, 0.6f, 0.4f, 1), "not a date");
            }
            ImGui.SetNextItemWidth(120);
            ImGui.InputText("Total", ref _total, 32);
            if (_total.Trim() != "" && ParsedTotal() == null)
            {
                ImGui.SameLine();
                ImGui.TextColored(new Vector4(1, 0.6f, 0.4f, 1), "not an amount");
            }
            ImGui.EndDisabled();

            ImGui.Separator();
            if (item.ForTransaction is { } fixedId)
            {
                ImGui.Text("For this transaction:");
                if (DatabaseClass.RawTransactions.TryGetValue(fixedId, out var tx))
                    TransactionTable("##fixed", new List<RawTransactions> { tx }, selectable: false);
                else
                    ImGui.TextDisabled($"Transaction {fixedId} (not in the loaded data)");
            }
            else
            {
                RefreshSuggestions();
                ImGui.Text("Suggested transactions");
                if (DatabaseClass.RawTransactions.Count == 0)
                    ImGui.TextDisabled("Open a bank CSV first (File > Open) to match receipts.");
                else if (_suggested.Count == 0)
                    ImGui.TextDisabled(ParsedTotal() == null ? "No total, so no suggestions; use Search all."
                        : "No debit of that amount from 1 day before to 5 days after; use Search all.");
                else
                    TransactionTable("##suggested", _suggested, selectable: true);

                if (ImGui.CollapsingHeader("Search all"))
                {
                    ImGui.SetNextItemWidth(160);
                    ImGui.InputTextWithHint("Amount contains", "e.g. 12.50", ref _search, 32);
                    var all = ReceiptMatcher.SearchByAmount(_search, DatabaseClass.RawTransactions.Values, LinkedElsewhere(), 100);
                    TransactionTable("##searchAll", all, selectable: true, height: 160);
                }
            }

            ImGui.Separator();
            ImGui.Text("Notes");
            ImGui.InputTextMultiline("##notes", ref _notes, 2000, new Vector2(-1, 70));
            if (_message != "")
                ImGui.TextColored(new Vector4(1, 0.6f, 0.4f, 1), _message);
            ImGui.EndChild();

            // Buttons
            int? target = item.ForTransaction ?? _selected;
            CollectSave();
            if (_saveTask != null)
                ImGui.TextDisabled("Converting the image to PNG...");
            ImGui.BeginDisabled(target == null || _ocrTask != null || _saveTask != null);
            if (ImGui.Button("Save"))
                Save(item, target!.Value);
            ImGui.EndDisabled();
            if (target == null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Pick a transaction first.");
            ImGui.SameLine();
            ImGui.BeginDisabled(_saveTask != null);
            if (ImGui.Button(item.ForTransaction == null ? "Skip" : "Cancel"))
                Skip(item);
            ImGui.EndDisabled();
        }
        ImGui.End();
        if (!open)
        {
            // Closing the window drops the rest of the batch without marking anything skipped.
            _queue.Clear();
            Finish();
        }
    }

    private static void TransactionTable(string id, List<RawTransactions> rows, bool selectable, float height = 0)
    {
        var flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.ScrollY;
        float h = height > 0 ? height : Math.Min(rows.Count + 1, 6) * ImGui.GetFrameHeightWithSpacing();
        if (!ImGui.BeginTable(id, 4, flags, new Vector2(0, h)))
            return;
        ImGui.TableSetupColumn("Date");
        ImGui.TableSetupColumn("Payee");
        ImGui.TableSetupColumn("Amount");
        ImGui.TableSetupColumn("Category");
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        foreach (var tx in rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            string date = tx.DateTime.ToString(DateFormat, CultureInfo.InvariantCulture);
            if (selectable)
            {
                if (ImGui.Selectable(date + id + tx.UniqueID, _selected == tx.UniqueID, ImGuiSelectableFlags.SpanAllColumns))
                    _selected = tx.UniqueID;
            }
            else
                ImGui.Text(date);
            ImGui.TableNextColumn(); ImGui.Text(tx.Payee ?? "");
            ImGui.TableNextColumn(); ImGui.Text(tx.Amount.ToString("0.00", CultureInfo.InvariantCulture));
            ImGui.TableNextColumn(); ImGui.TextDisabled(DatabaseClass.KeyMap.TryGetValue(tx.UniqueID, out var cat) ? cat : "");
        }
        ImGui.EndTable();
    }

    private static void Save(Item item, int id)
    {
        if (_date.Trim() != "" && ParsedDate() == null || _total.Trim() != "" && ParsedTotal() == null)
        {
            _message = "Fix the date or total first (or clear it).";
            return;
        }
        var existing = Receipts.Get(id);
        var record = new ReceiptRecord
        {
            ImagePath = item.ImagePath,
            OriginalPath = existing?.OriginalPath ?? item.ImagePath,
            Store = _store.Trim() == "" ? null : _store.Trim(),
            Date = ParsedDate(),
            Total = ParsedTotal(),
            OcrText = _ocrText,
            Notes = _notes,
            AddedAt = existing?.AddedAt ?? DateTime.Now,
        };
        if (item.ImagePath != null && ReceiptImages.NeedsConversion(item.ImagePath))
        {
            // JPEG/BMP: convert to PNG in receipts/ on a background thread, then link (see CollectSave).
            string source = item.ImagePath, folder = Receipts.ImagesFolder;
            _pendingSave = (item, id, record);
            _saveTask = Task.Run(() => ReceiptImages.Prepare(source, folder));
            _saveTimer.Restart();
            return;
        }
        Link(id, record);
    }

    private static void CollectSave()
    {
        if (_saveTask is not { } task || _pendingSave is not { } pending)
            return;
        PreparedImage prepared;
        if (task.IsCompleted)
            prepared = task.Result;
        else if (_saveTimer.Elapsed > SaveTimeout)
        {
            string source = pending.Item.ImagePath!;
            prepared = new PreparedImage(source, source,
                $"Converting {Path.GetFileName(source)} to PNG took too long; the receipt links to the original.");
        }
        else
            return;
        _saveTask = null;
        _pendingSave = null;
        pending.Record.ImagePath = prepared.ImagePath;
        pending.Record.OriginalPath = prepared.OriginalPath;
        if (prepared.Error != "")
            SafeFile.Warn(prepared.Error);   // the non-blocking banner; the link keeps the original
        if (_current == pending.Item)
            Link(pending.Id, pending.Record);
    }

    private static void Link(int id, ReceiptRecord record)
    {
        if (!Receipts.Link(id, record))
        {
            _message = "Couldn't save receipts.json (see the warning above).";
            return;
        }
        Status = $"Receipt linked to {DescribeTransaction(id)}.";
        Finish();
    }

    private static void Skip(Item item)
    {
        if (item.ForTransaction == null && item.ImagePath != null)
            Receipts.MarkSkipped(item.ImagePath);
        Finish();
    }

    public static string DescribeTransaction(int id) =>
        DatabaseClass.RawTransactions.TryGetValue(id, out var tx)
            ? $"{tx.DateTime.ToString(DateFormat, CultureInfo.InvariantCulture)} {tx.Payee} {tx.Amount.ToString("0.00", CultureInfo.InvariantCulture)}"
            : $"transaction {id}";

    // ---------- File > Attach receipts... picker (same approach as the CSV Open dialog) ----------

    public static bool PickerActive;
    private static DirectoryInfo _pickerDir = new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    private static string _pickerPath = "";
    private static readonly SortedSet<string> _picked = new(StringComparer.Ordinal);
    private static string _pickerError = "";

    public static void OpenPicker()
    {
        PickerActive = true;
        _picked.Clear();
        _pickerError = "";
        if (Receipts.WatchedFolder != "" && Directory.Exists(Receipts.WatchedFolder))
            _pickerDir = new DirectoryInfo(Receipts.WatchedFolder);
        _pickerPath = _pickerDir.FullName;
    }

    private static void DisplayPicker()
    {
        if (!PickerActive)
            return;
        ImGui.SetNextWindowSize(new Vector2(560, 440), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Attach receipts", ref PickerActive))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (ImGui.Button("Home")) GoTo(home);
            ImGui.SameLine();
            if (ImGui.Button("Desktop")) GoTo(Path.Combine(home, "Desktop"));
            ImGui.SameLine();
            if (ImGui.Button("Downloads")) GoTo(Path.Combine(home, "Downloads"));
            ImGui.SameLine();
            if (ImGui.Button("Pictures")) GoTo(Path.Combine(home, "Pictures"));
            ImGui.SameLine();
            if (ImGui.Button("Up") && _pickerDir.Parent != null) GoTo(_pickerDir.Parent.FullName);

            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputText("##pickerPath", ref _pickerPath, 512, ImGuiInputTextFlags.EnterReturnsTrue))
                GoTo(_pickerPath);

            float footer = ImGui.GetFrameHeightWithSpacing() * 3 + ImGui.GetTextLineHeightWithSpacing();
            ImGui.BeginChild("##pickerFiles", new Vector2(0, -footer), ImGuiChildFlags.Borders);
            try
            {
                foreach (var dir in _pickerDir.EnumerateDirectories().Where(d => !d.Name.StartsWith('.')).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                    if (ImGui.Selectable("[" + dir.Name + "]##d-" + dir.Name))
                        GoTo(dir.FullName);
                foreach (var file in _pickerDir.EnumerateFiles().Where(f => Receipts.IsImage(f.Name)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                {
                    bool on = _picked.Contains(file.FullName);
                    if (ImGui.Checkbox(file.Name + "##f-" + file.Name, ref on))
                    {
                        if (on) _picked.Add(file.FullName); else _picked.Remove(file.FullName);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                ImGui.TextDisabled("(" + e.Message + ")");
            }
            ImGui.EndChild();

            ImGui.BeginDisabled(_picked.Count == 0);
            if (ImGui.Button(_picked.Count > 1 ? $"Attach {_picked.Count} receipts" : "Attach receipt"))
            {
                QueueImages(_picked.ToList());
                PickerActive = false;
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.TextDisabled($"{_picked.Count} picked");

            string watched = Receipts.WatchedFolder;
            ImGui.Text("Receipt folder:");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Checked on startup and by File > Check receipt folder; new images are queued here.");
            ImGui.SameLine();
            if (ImGui.SmallButton("Watch this folder"))
                Receipts.SetWatchedFolder(_pickerDir.FullName);
            if (watched != "")
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Stop watching"))
                    Receipts.SetWatchedFolder("");
            }
            ImGui.TextWrapped(watched == "" ? "none" : watched);
            if (_pickerError != "")
                ImGui.TextColored(new Vector4(1, 0.6f, 0.4f, 1), _pickerError);
        }
        ImGui.End();
    }

    private static void GoTo(string path)
    {
        if (Directory.Exists(path))
        {
            _pickerDir = new DirectoryInfo(path);
            _pickerPath = _pickerDir.FullName;
            _pickerError = "";
        }
        else
            _pickerError = "No such folder: " + path;
    }
}
