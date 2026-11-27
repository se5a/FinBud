


using System.Numerics;
using System.Text;
using ImGuiNET;


public static class IMWindows
{
    public static bool IsActive_OpenFile = false;
    public static bool IsActive_Breakdown = false;
    public static bool IsActive_NewFilter = false;
    public static bool IsActive_ShowFilters = false;
    /// <summary>Set by File > Quit; the host loop exits when it sees this.</summary>
    public static bool QuitRequested = false;

    /// <summary>Size of every InputText buffer (fixed, null-terminated).</summary>
    public const int TextBufSize = 256;

    /// <summary>Copy a string into a fixed null-terminated UTF-8 buffer, truncating to fit.</summary>
    public static void SetText(byte[] buf, string? text)
    {
        Array.Clear(buf);
        if (string.IsNullOrEmpty(text))
            return;
        var bytes = Encoding.UTF8.GetBytes(text);
        int len = Math.Min(bytes.Length, buf.Length - 1);
        // don't cut a multi-byte UTF-8 sequence in half
        while (len > 0 && len < bytes.Length && (bytes[len] & 0xC0) == 0x80)
            len--;
        Array.Copy(bytes, buf, len);
    }

    /// <summary>Read a null-terminated UTF-8 buffer back into a string (without the trailing NULs).</summary>
    public static string GetText(byte[] buf)
    {
        int len = Array.IndexOf(buf, (byte)0);
        if (len < 0)
            len = buf.Length;
        return Encoding.UTF8.GetString(buf, 0, len);
    }

    private static unsafe ImTextureRef ToTextureRef(IntPtr texture)
    {
        return new ImTextureRef { _TexData = null, _TexID = texture };
    }

    /// <summary>Image button that falls back to a text button if the icon failed to load.</summary>
    private static bool IconButton(string id, ImgRefs img, string fallbackLabel)
    {
        if (ImageDict.TryGetValue(img, out var tex) && tex != IntPtr.Zero)
            return ImGui.ImageButton(id, ToTextureRef(tex), new Vector2(32, 32));
        return ImGui.Button(fallbackLabel + id);
    }
    public static void MainWindow()
    {
        var io = ImGui.GetIO();
        if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.Q, false))
            QuitRequested = true;
        
        if(IsActive_OpenFile)
            OpenFileDialog();
        if(IsActive_Breakdown)
            DisplayTable();
        if(IsActive_NewFilter)
            DisplayCreateNewFilter();
        if(IsActive_ShowFilters)
            DisplayShowFilters();
        FinBud.SankeyWindow.Display();
        FinBud.CategoriesWindow.Display();
        FinBud.BudgetWindow.Display();
        FinBud.WeeklyWindow.Display();
        FinBud.PayCalculatorWindow.Display();
        if (!_receiptFolderChecked)
        {
            _receiptFolderChecked = true;
            FinBud.ReceiptWindow.CheckWatchedFolder(report: false);   // startup check of the receipt folder
        }
        FinBud.ReceiptWindow.Display();
        
        if (!ImGui.BeginMainMenuBar())
            return;
        if (ImGui.BeginMenu("File"))
        {
            if (ImGui.MenuItem("Open"))
            {
                IsActive_OpenFile = true;
                
            }
            if (ImGui.MenuItem("Attach receipts..."))
                FinBud.ReceiptWindow.OpenPicker();
            if (ImGui.MenuItem("Check receipt folder", "", false, FinBud.Receipts.WatchedFolder != ""))
                FinBud.ReceiptWindow.CheckWatchedFolder(report: true);
            ImGui.Separator();
            if (ImGui.MenuItem("Quit", "CTRL+Q"))
            {
                QuitRequested = true;
            }
            ImGui.EndMenu(); 
        }
        if (ImGui.BeginMenu("Edit"))
        {
            
            if(ImGui.MenuItem("Create Filter", ""))
            {
                IsActive_NewFilter = true;
            }
            if(ImGui.MenuItem("Edit Filters", ""))
            {
                IsActive_ShowFilters = true;
            }
            if (ImGui.MenuItem("Categories", "", FinBud.CategoriesWindow.IsActive))
                FinBud.CategoriesWindow.IsActive = !FinBud.CategoriesWindow.IsActive;
            if(ImGui.MenuItem("Save Filters", ""))
            {
                DatabaseClass.SerialiseConfigs();
            }
            ImGui.Separator();
            if (ImGui.MenuItem("Undo", "CTRL+Z")) {}
            if (ImGui.MenuItem("Redo", "CTRL+Y", false, false)) {}  // Disabled item
            ImGui.Separator();
            if (ImGui.MenuItem("Cut", "CTRL+X")) {}
            if (ImGui.MenuItem("Copy", "CTRL+C")) {}
            if (ImGui.MenuItem("Paste", "CTRL+V")) {}
            
            ImGui.Separator();
            if (ImGui.MenuItem("Find", "CTRL+F")) {}
            if (ImGui.MenuItem("Replace", "CTRL+R")) {}
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("View"))
        {
            if (ImGui.MenuItem("Sankey", "", FinBud.SankeyWindow.IsActive))
                FinBud.SankeyWindow.IsActive = !FinBud.SankeyWindow.IsActive;
            if (ImGui.MenuItem("Budget", "", FinBud.BudgetWindow.IsActive))
                FinBud.BudgetWindow.IsActive = !FinBud.BudgetWindow.IsActive;
            if (ImGui.MenuItem("Weekly", "", FinBud.WeeklyWindow.IsActive))
                FinBud.WeeklyWindow.IsActive = !FinBud.WeeklyWindow.IsActive;
            if (ImGui.MenuItem("Pay Calculator", "", FinBud.PayCalculatorWindow.IsActive))
                FinBud.PayCalculatorWindow.IsActive = !FinBud.PayCalculatorWindow.IsActive;
            ImGui.EndMenu();
        }
        if (ImGui.BeginMenu("Help"))
        {
            ImGui.MenuItem("About");
            ImGui.EndMenu(); 
        }
        if (FinBud.ReceiptWindow.Status != "")
        {
            ImGui.Separator();
            if (ImGui.SmallButton("x##receiptstatus"))
                FinBud.ReceiptWindow.ClearStatus();
            ImGui.TextDisabled(FinBud.ReceiptWindow.Status);
        }
        // Non-blocking warning banner for file save/load problems (SafeFile); stays until dismissed.
        if (SafeFile.Warning != "")
        {
            ImGui.Separator();
            if (ImGui.SmallButton("Dismiss##filewarning"))
                SafeFile.ClearWarning();
            ImGui.TextColored(new Vector4(1, 0.75f, 0.2f, 1), "Warning: " + SafeFile.Warning);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(SafeFile.WarningDetail == "" ? SafeFile.Warning : SafeFile.Warning + "\n" + SafeFile.WarningDetail);
        }
        ImGui.EndMainMenuBar();
    }

    private static bool _receiptFolderChecked;

    public enum ImgRefs
    {
        root,
        home,
        downloads,
        desktop
    }

    public static Dictionary<ImgRefs, IntPtr> ImageDict = new Dictionary<ImgRefs, IntPtr>();

    public static Dictionary<ImgRefs, string> Imagefilenames = new Dictionary<ImgRefs, string>()
    {
        {ImgRefs.root, "root.bmp"},
        {ImgRefs.home, "home.bmp"},
        {ImgRefs.downloads, "downloads.bmp"},
        {ImgRefs.desktop, "desktop.bmp"},
    };

    private static byte[] _pathTextBuf = new byte[TextBufSize];
    private static string _pathTextShown = "";
    
    private static DirectoryInfo _homeDir = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    private static DirectoryInfo _rootDir = new DirectoryInfo(Directory.GetCurrentDirectory()).Root;
    // GetFolderPath returns "" when a folder doesn't exist (e.g. no ~/Desktop), so fall back to home.
    private static DirectoryInfo _desktopDir = DirOrHome(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
    private static DirectoryInfo _downloadDir = DirOrHome(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));

    private static DirectoryInfo DirOrHome(string path)
    {
        if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
            return new DirectoryInfo(path);
        return new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }
    
    private static FileSystemInfo _selectedItem = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    private static DirectoryInfo _curDir = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    public static void OpenFileDialog()
    {
        
        ImGui.SetNextWindowSize(new Vector2(520, 420), ImGuiCond.FirstUseEver);
        if(ImGui.Begin("Open File", ref IsActive_OpenFile, ImGuiWindowFlags.NoScrollbar))
        {
            if (IconButton("##rootBtn", ImgRefs.root, "Root"))
            {
                _curDir = _rootDir;
            }
            ImGui.SameLine();
            if (IconButton("##homeBtn", ImgRefs.home, "Home"))
            {
                _curDir = _homeDir;
            }ImGui.SameLine();
            if (IconButton("##desktpBtn", ImgRefs.desktop, "Desktop"))
            {
                _curDir = _desktopDir;
            }ImGui.SameLine();
            if (IconButton("##dwnldBtn", ImgRefs.downloads, "Downloads"))
            {
                _curDir = _downloadDir;
            }
            
            var width = ImGui.GetContentRegionAvail().X;
            // Only refresh the text box when the selection changes, so typing isn't overwritten every frame.
            if (_pathTextShown != _selectedItem.FullName)
            {
                _pathTextShown = _selectedItem.FullName;
                SetText(_pathTextBuf, _pathTextShown);
            }
            ImGui.PushItemWidth(width);
            if (ImGui.InputText("##path", _pathTextBuf, (uint)_pathTextBuf.Length))
            {
                var stringPath = GetText(_pathTextBuf);
                if (!string.IsNullOrEmpty(stringPath))
                {
                    if(Directory.Exists(stringPath))
                    {
                        _curDir = new DirectoryInfo(stringPath);
                        _selectedItem = _curDir;
                        _pathTextShown = _selectedItem.FullName;
                    }
                }
            }
            ImGui.PopItemWidth();

            var regionsize = ImGui.GetContentRegionAvail();
            var texthight = ImGui.GetTextLineHeightWithSpacing();
            var spacehight = texthight - ImGui.GetTextLineHeight();
            Vector2 size = new Vector2(regionsize.X, regionsize.Y -(texthight + spacehight * 2));
            ImGui.BeginChild("##FileTree", size);
            
            RecursiveDirectoryDisplay(_curDir);
            
            ImGui.EndChild();
            ImGui.Separator();
            ImGui.BeginDisabled((_selectedItem.Attributes & FileAttributes.Directory) == FileAttributes.Directory);
            if (ImGui.Button("Open"))
            {
                try
                {
                    var rawItems = DatabaseClass.ReadCSV((FileInfo)_selectedItem);
                    _lastImport = DatabaseClass.ProcessRawItems(rawItems);
                    DatabaseClass.CreateDatabase(DatabaseClass.RawTransactions.Values.ToArray());
                    _openError = "";
                    IsActive_Breakdown = true;
                    IsActive_OpenFile = false;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _openError = "Could not read file: " + e.Message;
                }
            }
            ImGui.EndDisabled();
            if (!string.IsNullOrEmpty(_openError))
                ImGui.TextColored(new Vector4(1, 0.4f, 0.4f, 1), _openError);
        }
        ImGui.End();
    }
    private static DatabaseClass.ImportResult _lastImport;
    private static string _openError = "";
    
    public static void DisplayTable()
    {
        
        var db = DatabaseClass.DatabaseItems;
        ImGui.SetNextWindowSize(new Vector2(900, 500), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Breakdown", ref IsActive_Breakdown))
        {
            ImGui.Text("Total Transactions: " + DatabaseClass.RawTransactions.Count);
            if (_lastImport.Skipped > 0 || _lastImport.Duplicates > 0)
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"(last import: {_lastImport.Imported} added, {_lastImport.Duplicates} duplicates, {_lastImport.Skipped} unreadable rows skipped)");
            }
            // Category changes are applied after the table is drawn, so the dictionary isn't
            // modified while we're enumerating it.
            (RawTransactions item, string from, string to)? pendingMove = null;
            int? pendingReset = null;
            // Leave room for the hint bar under the table so it stays visible however long the table is.
            float barHeight = _hint != null ? ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 2 : 0;
            ImGui.BeginChild("##breakdownTable", new Vector2(0, -barHeight));
            if (ImGui.BeginTable("Breakdown", 10, ImGuiTableFlags.Borders | ImGuiTableFlags.SizingFixedFit))
            {
                ImGui.TableHeadersRow();
                ImGui.TableSetColumnIndex(0);
                ImGui.TableHeader("Entity");
                ImGui.TableSetColumnIndex(1);
                ImGui.TableHeader("Count");
                ImGui.TableSetColumnIndex(2);
                ImGui.TableHeader("Date");
                ImGui.TableSetColumnIndex(3);
                ImGui.TableHeader("Payee");
                ImGui.TableSetColumnIndex(4);
                ImGui.TableHeader("Memo");
                ImGui.TableSetColumnIndex(5);
                ImGui.TableHeader("Week Avg");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Total divided by weeks in this category's own date span (its first to last transaction).");
                ImGui.TableSetColumnIndex(6);
                ImGui.TableHeader("Amount");
                ImGui.TableSetColumnIndex(8);
                ImGui.TableHeader("Target/wk");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Weekly target. Compared with the actual weekly amount using weeks across all data (first to last transaction overall).");
                ImGui.TableSetColumnIndex(9);
                ImGui.TableHeader("Diff");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Target minus actual weekly, with actual using weeks across all data (first to last transaction overall).");

                // Actual weekly figures for Target/wk and Diff: all data, weeks counted across ALL transactions.
                _breakdownActuals = FinBud.Budget.Actuals();

                // Categories as a tree: each node's row shows totals rolled up over its whole subtree.
                var tree = DatabaseClass.CategoryTree();
                var shown = new HashSet<string>();
                // Deepest first, so a parent is shown when any descendant has rows.
                for (int t = tree.Count - 1; t >= 0; t--)
                {
                    var name = tree[t].Name;
                    if (db.ContainsKey(name) || DatabaseClass.ChildrenOf(name).Any(shown.Contains))
                        shown.Add(name);
                }
                foreach (var (name, depth) in tree)
                {
                    if (depth == 0 && shown.Contains(name))
                        DrawCategoryNode(name, shown, ref pendingMove, ref pendingReset);
                }

                ImGui.EndTable();
            }
            ImGui.EndChild();

            DrawHintBar();
            DrawRemoveReceiptPopup();

            if (pendingReset is { } resetId)
            {
                DatabaseClass.ResetToFilter(resetId);
                _hint = null; // another edit: drop any earlier hint
            }
            if (pendingMove is { } move)
            {
                // A hand move: saved as a manual override (overrides.json) so it survives restarts and re-imports.
                DatabaseClass.MoveByHand(move.item, move.from, move.to);
                // A new edit replaces any earlier hint; the earlier single change stays as it is.
                ShowHintFor(move.item, move.to);
            }
        }
        ImGui.End();
    }

    // ---- Hint bar: "Apply <Cat> to N similar <payee> rows?" after a dropdown move ----

    private sealed class SimilarHint
    {
        public RawTransactions Moved;
        public string Target = "";
        public string PayeeKey = "";
        public List<RawTransactions> Rows = new();
    }

    private static SimilarHint? _hint;

    private static void ShowHintFor(RawTransactions moved, string target)
    {
        _hint = null;
        if (!DatabaseClass.KeyMap.TryGetValue(moved.UniqueID, out var cat) || cat != target)
            return; // the move didn't happen
        var rows = DatabaseClass.FindSimilar(moved, target);
        if (rows.Count == 0)
            return; // no bar when there's nothing similar
        _hint = new SimilarHint
        {
            Moved = moved,
            Target = target,
            PayeeKey = DatabaseClass.NormalisePayee(moved.Payee),
            Rows = rows,
        };
    }

    private static void SimilarRowsTooltip(SimilarHint hint)
    {
        if (!ImGui.BeginItemTooltip())
            return;
        ImGui.Text($"Rows that Apply will move to {hint.Target}:");
        if (ImGui.BeginTable("##similar", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg))
        {
            foreach (var rt in hint.Rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.Text(rt.DateTime.ToShortDateString());
                ImGui.TableNextColumn(); ImGui.Text(rt.Payee ?? "");
                ImGui.TableNextColumn(); ImGui.Text(rt.Amount.ToString("0.00"));
                ImGui.TableNextColumn(); ImGui.TextDisabled(DatabaseClass.KeyMap.TryGetValue(rt.UniqueID, out var cat) ? "(now " + cat + ")" : "");
            }
            ImGui.EndTable();
        }
        ImGui.EndTooltip();
    }

    private static void DrawHintBar()
    {
        if (_hint is not { } hint)
            return;
        ImGui.Separator();
        string noun = hint.Rows.Count == 1 ? "row" : "rows";
        ImGui.AlignTextToFramePadding();
        ImGui.Text($"Apply {hint.Target} to {hint.Rows.Count} similar {hint.PayeeKey} {noun}?");
        SimilarRowsTooltip(hint);
        ImGui.SameLine();
        if (ImGui.Button("Apply"))
        {
            DatabaseClass.ApplyToSimilar(hint.Rows.Select(r => r.UniqueID), hint.Target);
            _hint = null;
        }
        SimilarRowsTooltip(hint);
        ImGui.SameLine();
        if (ImGui.Button("Make filter"))
        {
            OpenNewFilterPrefilled(hint.Target, DatabaseClass.SuggestPayeePattern(hint.Moved.Payee), "");
            _hint = null;
        }
        ImGui.SameLine();
        if (ImGui.Button("Dismiss"))
            _hint = null;
    }

    /// <summary>
    /// One category row (expandable) with totals for its whole subtree, then (when open) its child
    /// categories and the transactions assigned to the category itself.
    /// </summary>
    private static FinBud.BudgetActuals? _breakdownActuals;
    private static readonly Vector4 _receiptMarkerColour = new(0.55f, 0.8f, 1f, 1f);
    private static int? _removeReceiptFor;

    private static string ReceiptTooltip(FinBud.ReceiptRecord r)
    {
        string text = "Receipt: " + (r.Store ?? "(no store)");
        if (r.Total is { } t)
            text += "  " + t.ToString("0.00");
        if (r.Notes.Trim() != "")
            text += "\n" + r.Notes.Trim();
        return text;
    }

    /// <summary>Right-click menu on a transaction row (its category combo or date): Receipt... / Remove receipt.</summary>
    private static void ReceiptContextMenu(string popupId, int id, FinBud.ReceiptRecord? receipt)
    {
        if (!ImGui.BeginPopupContextItem(popupId))
            return;
        if (ImGui.MenuItem("Receipt..."))
            FinBud.ReceiptWindow.OpenForTransaction(id);
        if (receipt != null && ImGui.MenuItem("Remove receipt"))
            _removeReceiptFor = id;
        ImGui.EndPopup();
    }

    /// <summary>Confirm for a row's "Remove receipt". The image file is never deleted.</summary>
    private static void DrawRemoveReceiptPopup()
    {
        if (_removeReceiptFor != null && !ImGui.IsPopupOpen("Remove receipt?"))
            ImGui.OpenPopup("Remove receipt?");
        if (!ImGui.BeginPopupModal("Remove receipt?", ImGuiWindowFlags.AlwaysAutoResize))
            return;
        int id = _removeReceiptFor ?? -1;
        ImGui.Text("Remove the receipt from " + FinBud.ReceiptWindow.DescribeTransaction(id) + "?");
        ImGui.TextDisabled("Its notes and details are removed. The image file is not deleted.");
        if (ImGui.Button("Remove"))
        {
            FinBud.Receipts.Remove(id);
            _removeReceiptFor = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            _removeReceiptFor = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }
    private static readonly Vector4 _overBudgetColour = new(0.95f, 0.55f, 0.5f, 1f);

    /// <summary>Target/wk (rolled up: own + sub-categories; grey when sub-categories contribute) and Diff (target minus actual weekly).</summary>
    private static void DrawTargetCells(string name)
    {
        if (_breakdownActuals == null || FinBud.Budget.TargetFor(name) is not { } target)
            return;
        decimal actual = FinBud.Budget.ActualWeekly(name, _breakdownActuals);
        ImGui.TableSetColumnIndex(8);
        string targetText = target.Weekly.ToString("0.00") + (target.IsIncome ? " in" : "");
        // Grey = the figure includes sub-categories' targets.
        if (target.IncludesChildren)
            ImGui.TextDisabled(targetText);
        else
            ImGui.Text(targetText);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip((target.IncludesChildren ? "Target including sub-categories" : "Target") + (target.IsIncome ? " (income)" : " (expense)")
                + "\nActual weekly: " + Math.Abs(actual).ToString("0.00"));
        ImGui.TableSetColumnIndex(9);
        string diffText = FinBud.Budget.Diff(target, actual).ToString("0.00");
        if (FinBud.Budget.IsOverBudget(target, actual))
            ImGui.TextColored(_overBudgetColour, diffText);
        else if (target.IncludesChildren)
            ImGui.TextDisabled(diffText);
        else
            ImGui.Text(diffText);
    }

    private static void DrawCategoryNode(string name, HashSet<string> shown,
        ref (RawTransactions item, string from, string to)? pendingMove, ref int? pendingReset)
    {
        var total = DatabaseClass.Rollup(name);
        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);
        bool open = ImGui.TreeNodeEx(name + "###node-" + name);

        ImGui.TableSetColumnIndex(1);
        ImGui.Text(total.TotalCount.ToString());
        ImGui.TableSetColumnIndex(5);
        ImGui.Text(total.WeekAverage.ToString("0.00"));
        ImGui.TableSetColumnIndex(total.TotalAmount < 0 ? 6 : 7);
        ImGui.Text(total.TotalAmount.ToString("0.00"));
        DrawTargetCells(name);

        if (!open)
            return;
        foreach (var child in DatabaseClass.ChildrenOf(name))
        {
            if (shown.Contains(child))
                DrawCategoryNode(child, shown, ref pendingMove, ref pendingReset);
        }
        foreach (var id in total.IDArray ?? Array.Empty<int>())
        {
            if (!DatabaseClass.RawTransactions.TryGetValue(id, out var rt))
                continue;
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            bool hasOverride = DatabaseClass.HasOverride(id);
            var receipt = FinBud.Receipts.Get(id);
            if (ImGui.BeginCombo("##cat" + id, name))
            {
                if (ImGui.Selectable("Receipt..."))
                    FinBud.ReceiptWindow.OpenForTransaction(id);
                if (receipt != null && ImGui.Selectable("Remove receipt"))
                    _removeReceiptFor = id;
                ImGui.Separator();
                if (hasOverride && ImGui.Selectable("Reset to filter"))
                    pendingReset = id;
                if (hasOverride)
                    ImGui.Separator();
                foreach (var (option, optionDepth) in DatabaseClass.CategoryTree())
                {
                    bool isSelected = name == option;
                    // indent children under their parent
                    if (ImGui.Selectable(new string(' ', optionDepth * 4) + option + "###opt-" + option, isSelected) && !isSelected)
                    {
                        // from = this row's current category, to = the one picked
                        pendingMove = (rt, name, option);
                    }
                    if (isSelected)
                        ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
            ReceiptContextMenu("##rcpt-combo" + id, id, receipt);
            if (hasOverride)
            {
                ImGui.TableSetColumnIndex(1);
                ImGui.TextDisabled("*");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Moved by hand");
            }
            if (receipt != null)
            {
                ImGui.TableSetColumnIndex(1);
                if (hasOverride)
                    ImGui.SameLine();
                ImGui.TextColored(_receiptMarkerColour, "R");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(ReceiptTooltip(receipt) + "\n(right-click the date for Receipt... / Remove receipt)");
            }
            ImGui.TableSetColumnIndex(2);
            // Selectable (no action on click) so the date can carry the row's right-click receipt menu.
            ImGui.Selectable(rt.DateTime.ToShortDateString() + "##date" + id);
            ReceiptContextMenu("##rcpt-date" + id, id, receipt);
            ImGui.TableSetColumnIndex(3);
            ImGui.Text(rt.Payee);
            ImGui.TableSetColumnIndex(4);
            ImGui.Text(rt.Memo);
            ImGui.TableSetColumnIndex(6);
            ImGui.Text(rt.Amount.ToString());
        }
        ImGui.TreePop();
    }

    
    private static readonly EnumerationOptions _dirEnumOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
    };

    public static void RecursiveDirectoryDisplay(DirectoryInfo parentNode)
    {
        //don't show if hidden file/directory
        if((parentNode.Attributes & FileAttributes.Hidden) == FileAttributes.Hidden)
            return;
        
        ImGui.PushID(parentNode.Name);
        
        //ImGui.SetNextItemOpen();
        if(ImGui.TreeNodeEx(parentNode.Name, ImGuiTreeNodeFlags.SpanFullWidth))
        {
            _curDir = parentNode;
            //_selectedItem = parentNode;
            try
            {
                foreach (var childNode in parentNode.EnumerateDirectories("*", _dirEnumOptions))
                {
                    RecursiveDirectoryDisplay(childNode);
                }

                foreach (var fileInfo in parentNode.EnumerateFiles("*", _dirEnumOptions))
                {
                    if (fileInfo.Extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
                    {
                        var name = fileInfo.Name;
                        if (ImGui.Selectable(name))
                        {
                            _selectedItem = fileInfo;
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // e.g. a folder we can't read: show it instead of crashing the app
                ImGui.TextDisabled("(" + e.Message + ")");
            }
            
            ImGui.TreePop();
        }
        

        ImGui.PopID();
    }

    private static readonly byte[] _newFilterNameBuf = new byte[TextBufSize];
    private static readonly byte[] _newFilterMemoBuf = new byte[TextBufSize];
    private static readonly byte[] _newFilterPayeeBuf = new byte[TextBufSize];
    private static string _newFilterError = "";
    private static readonly FilterPreview _newFilterPreview = new();

    /// <summary>Open the New Filter window with the given values (used by the hint bar's "Make filter").</summary>
    public static void OpenNewFilterPrefilled(string name, string payeePattern, string memoPattern)
    {
        SetText(_newFilterNameBuf, name);
        SetText(_newFilterPayeeBuf, payeePattern);
        SetText(_newFilterMemoBuf, memoPattern);
        _newFilterError = "";
        IsActive_NewFilter = true;
        _focusNewFilter = true;
    }
    private static bool _focusNewFilter;

    // ---- Edit Filters ----

    private static readonly byte[] _editMemoBuf = new byte[TextBufSize];
    private static readonly byte[] _editPayeeBuf = new byte[TextBufSize];
    private static int _editIndex = -1;
    private static string _editError = "";
    private static readonly FilterPreview _editPreview = new();

    private static void BeginEditFilter(int index, ItemConfig config)
    {
        _editIndex = index;
        _editError = "";
        SetText(_editMemoBuf, config.MemoRegexString);
        SetText(_editPayeeBuf, config.PayeeRegexString);
    }

    public static void DisplayShowFilters()
    {
        ImGui.SetNextWindowSize(new Vector2(700, 500), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Filters", ref IsActive_ShowFilters))
        {
            var list = DatabaseClass.FilterConfigList;
            if (_editIndex >= list.Count)
                _editIndex = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var config = list[i];
                ImGui.PushID(i);
                ImGui.Text("Name: " + config.EntityName);
                ImGui.SameLine();
                ImGui.TextDisabled(config.IgnoreCase ? "(ignores case)" : "(case-sensitive)");

                if (_editIndex != i)
                {
                    ImGui.Text("Memo:  " + config.MemoRegexString);
                    bool dbl = ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(0);
                    ImGui.Text("Payee: " + config.PayeeRegexString);
                    dbl |= ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(0);
                    if (ImGui.Button("Edit") || dbl)
                        BeginEditFilter(i, config);
                }
                else
                {
                    ImGui.InputText("Memo Filter", _editMemoBuf, (uint)_editMemoBuf.Length);
                    ImGui.InputText("Payee Filter", _editPayeeBuf, (uint)_editPayeeBuf.Length);
                    var edited = new ItemConfig
                    {
                        EntityName = config.EntityName,
                        MemoRegexString = GetText(_editMemoBuf),
                        PayeeRegexString = GetText(_editPayeeBuf),
                        IgnoreCase = true, // saving an edit makes the filter case-insensitive
                    };
                    DrawFilterPreview("##editpreview", edited, _editPreview);
                    if (ImGui.Button("Apply"))
                    {
                        _editError = DatabaseClass.UpdateFilter(i, edited);
                        if (_editError == "")
                            _editIndex = -1;
                    }
                    ImGui.SameLine();
                    if (ImGui.Button("Cancel"))
                    {
                        _editIndex = -1;
                        _editError = "";
                    }
                    ImGui.SameLine();
                    ImGui.TextDisabled("Applies to the next import; use Save to keep it.");
                    if (_editError != "")
                        ImGui.TextColored(new Vector4(1, 0.4f, 0.4f, 1), _editError);
                }
                ImGui.PopID();
                ImGui.Separator();
            }

            if (ImGui.Button("New"))
                IsActive_NewFilter = true;
            ImGui.SameLine();
            if(ImGui.Button("Save"))
                DatabaseClass.SerialiseConfigs();
        }
        ImGui.End(); // every Begin() needs an End(), even when Begin returns false
    }

    public static void DisplayCreateNewFilter()
    {
        ImGui.SetNextWindowSize(new Vector2(700, 420), ImGuiCond.FirstUseEver);
        if (_focusNewFilter)
        {
            ImGui.SetNextWindowFocus();
            _focusNewFilter = false;
        }
        if (ImGui.Begin("New Filter", ref IsActive_NewFilter))
        {
            ImGui.InputText("Name", _newFilterNameBuf, (uint)_newFilterNameBuf.Length);
            ImGui.InputText("Memo Filter", _newFilterMemoBuf, (uint)_newFilterMemoBuf.Length);
            ImGui.InputText("Payee Filter", _newFilterPayeeBuf, (uint)_newFilterPayeeBuf.Length);

            ItemConfig newConfig = new ItemConfig()
            {
                EntityName = GetText(_newFilterNameBuf).Trim(),
                MemoRegexString = GetText(_newFilterMemoBuf),
                PayeeRegexString = GetText(_newFilterPayeeBuf),
                IgnoreCase = true, // new filters are case-insensitive
            };
            DrawFilterPreview("##newpreview", newConfig, _newFilterPreview);
            ImGui.TextDisabled("Creating re-sorts only OtherDebit/OtherIncome rows; rows in other categories stay put.");

            if (ImGui.Button("Create New"))
            {
                _newFilterError = DatabaseClass.ValidateFilter(newConfig);
                if (_newFilterError == "")
                {
                    // Re-categorises OtherDebit/OtherIncome and frees their KeyMap entries,
                    // so rows that don't match the new filter go back instead of vanishing.
                    DatabaseClass.AddFilterAndReapply(newConfig);
                }
            }
            if (_newFilterError != "")
                ImGui.TextColored(new Vector4(1, 0.4f, 0.4f, 1), _newFilterError);
        }
        ImGui.End();
    }

    // ---- Live preview shared by New Filter and Edit Filters ----

    /// <summary>Cached matches for one editor, recomputed only when the patterns or the data change.</summary>
    private sealed class FilterPreview
    {
        public string Payee = "\0";
        public string Memo = "\0";
        public int RowCount = -1;
        public string Error = "";
        public List<RawTransactions> Rows = new();
    }

    private static void DrawFilterPreview(string id, ItemConfig config, FilterPreview cache)
    {
        if (cache.Payee != config.PayeeRegexString || cache.Memo != config.MemoRegexString
            || cache.RowCount != DatabaseClass.RawTransactions.Count)
        {
            cache.Payee = config.PayeeRegexString;
            cache.Memo = config.MemoRegexString;
            cache.RowCount = DatabaseClass.RawTransactions.Count;
            cache.Rows.Clear();
            cache.Error = "";
            if (string.IsNullOrWhiteSpace(config.PayeeRegexString) && string.IsNullOrWhiteSpace(config.MemoRegexString))
                cache.Error = "Enter a payee or memo pattern to preview matches.";
            else
            {
                // validate patterns only (the name may still be empty while typing)
                var probe = config;
                probe.EntityName = "preview";
                cache.Error = DatabaseClass.ValidateFilter(probe);
                if (cache.Error == "")
                {
                    try
                    {
                        cache.Rows = DatabaseClass.FindFilterMatches(config);
                    }
                    catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
                    {
                        cache.Rows = new List<RawTransactions>();
                        cache.Error = "Pattern is too slow (timed out); avoid nested repeats like (a+)+.";
                    }
                }
            }
        }

        if (cache.Error != "")
        {
            ImGui.TextDisabled(cache.Error);
            return;
        }
        ImGui.Text($"Matches {cache.Rows.Count} of {DatabaseClass.RawTransactions.Count} rows (ignoring case)");
        if (cache.Rows.Count == 0)
            return;
        var flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit;
        if (ImGui.BeginTable(id, 6, flags, new Vector2(0, 180)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("Date");
            ImGui.TableSetupColumn("Type");
            ImGui.TableSetupColumn("Payee");
            ImGui.TableSetupColumn("Memo");
            ImGui.TableSetupColumn("Amount");
            ImGui.TableSetupColumn("Category");
            ImGui.TableHeadersRow();
            foreach (var rt in cache.Rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.Text(rt.DateTime.ToShortDateString());
                ImGui.TableNextColumn(); ImGui.Text(rt.TranType ?? "");
                ImGui.TableNextColumn(); ImGui.Text(rt.Payee ?? "");
                ImGui.TableNextColumn(); ImGui.Text(rt.Memo ?? "");
                ImGui.TableNextColumn(); ImGui.Text(rt.Amount.ToString("0.00"));
                ImGui.TableNextColumn(); ImGui.Text(DatabaseClass.KeyMap.TryGetValue(rt.UniqueID, out var cat) ? cat : "");
            }
            ImGui.EndTable();
        }
    }
}
