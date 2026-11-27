using System.Globalization;
using System.Numerics;
using ImGuiNET;

namespace FinBud;

/// <summary>
/// Edit &gt; Categories: add a category (optionally under a parent), set or clear any category's parent, and
/// set its budget target (amount, frequency, income/expense). Tree changes are saved to categories.json and
/// targets to budget.json straight away. Rename and Delete (with a "move transactions to" picker) keep every
/// file in step and back the files up first (see DatabaseClass.RenameCategory/DeleteCategory).
/// </summary>
public static class CategoriesWindow
{
    public static bool IsActive;
    const string TopLevel = "(top level)";
    static string _newName = "";
    static string? _newParent;
    static string _message = "";
    static bool _messageIsError;

    const string RenamePopup = "Rename category";
    const string DeletePopup = "Delete category";
    const string Uncategorised = "Uncategorised";
    static readonly Vector4 ErrorColour = new(1, 0.4f, 0.4f, 1);
    static string? _renaming;          // category the rename popup is for
    static string _renameText = "";
    static string _renameError = "";
    static string? _deleting;          // category the delete dialog is for
    static string? _deleteMoveTo;      // null = Uncategorised
    static string _deleteError = "";
    static string? _openPopup;         // popup to open after the table (same ID stack as BeginPopup)

    static CategoriesWindow() => DatabaseClass.CategoryEdited += OnCategoryEdited;

    /// <summary>Keep window state keyed by category name in step with a rename (or drop it on delete).</summary>
    static void OnCategoryEdited(string oldName, string? newName)
    {
        if (_targetText.Remove(oldName, out var pending) && newName != null)
            _targetText[newName] = pending;
        if (_newParent == oldName)
            _newParent = newName;
    }

    public static void Display()
    {
        if (!IsActive)
            return;
        ImGui.SetNextWindowSize(new Vector2(880, 420), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Categories", ref IsActive))
        {
            var tree = DatabaseClass.CategoryTree();

            ImGui.TextUnformatted("Add a category");
            ImGui.SetNextItemWidth(160);
            ImGui.InputText("##newcat", ref _newName, 64);
            ImGui.SameLine();
            ImGui.TextUnformatted("under");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(150);
            ParentCombo("##newparent", null, _newParent, tree, picked => _newParent = picked);
            ImGui.SameLine();
            if (ImGui.Button("Add"))
            {
                string error = DatabaseClass.AddCategory(_newName, _newParent);
                SetMessage(error == "" ? $"Added \"{_newName.Trim()}\"." : error, error != "");
                if (error == "")
                    _newName = "";
            }
            if (_message != "")
            {
                if (_messageIsError)
                    ImGui.TextColored(new Vector4(1, 0.4f, 0.4f, 1), _message);
                else
                    ImGui.TextDisabled(_message);
            }

            ImGui.Separator();
            if (ImGui.BeginTable("##categories", 6, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY))
            {
                ImGui.TableSetupColumn("Category");
                ImGui.TableSetupColumn("Parent", ImGuiTableColumnFlags.WidthFixed, 170);
                ImGui.TableSetupColumn("Target", ImGuiTableColumnFlags.WidthFixed, 210);
                ImGui.TableSetupColumn("Per", ImGuiTableColumnFlags.WidthFixed, 120);
                ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 90);
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 120);
                ImGui.TableHeadersRow();
                foreach (var (name, depth) in tree)
                {
                    ImGui.TableNextRow();
                    ImGui.TableSetColumnIndex(0);
                    ImGui.TextUnformatted(new string(' ', depth * 4) + name);
                    ImGui.TableSetColumnIndex(1);
                    ImGui.SetNextItemWidth(-1);
                    string child = name;
                    ParentCombo("##parent-" + name, name, DatabaseClass.ParentOf(name), tree, picked =>
                    {
                        string error = DatabaseClass.SetParent(child, picked);
                        SetMessage(error == "" ? (picked == null ? $"\"{child}\" is now top level." : $"\"{child}\" is now under \"{picked}\".") : error, error != "");
                    });
                    DrawTargetCells(name);
                    if (!DatabaseClass.IsBuiltInCategory(name))
                    {
                        ImGui.TableSetColumnIndex(5);
                        if (ImGui.SmallButton("Rename##" + name))
                        {
                            _renaming = name;
                            _renameText = name;
                            _renameError = "";
                            _openPopup = RenamePopup;
                        }
                        ImGui.SameLine();
                        if (ImGui.SmallButton("Delete##" + name))
                        {
                            _deleting = name;
                            _deleteMoveTo = null;
                            _deleteError = "";
                            _openPopup = DeletePopup;
                        }
                    }
                }
                ImGui.EndTable();
            }
            if (_openPopup != null)
            {
                ImGui.OpenPopup(_openPopup);
                _openPopup = null;
            }
            DrawRenamePopup();
            DrawDeletePopup();
        }
        ImGui.End();
    }

    /// <summary>Text being typed into each Target box, until the box loses focus.</summary>
    static readonly Dictionary<string, string> _targetText = new();

    static string AmountText(decimal amount) => amount.ToString("0.##", CultureInfo.CurrentCulture);

    static bool TryParseAmount(string text, out decimal amount) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out amount)
        || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount);

    /// <summary>Target amount (blank = no target), frequency and income/expense for one category.</summary>
    static void DrawTargetCells(string name)
    {
        var target = FinBud.Budget.TargetOf(name);
        var rolled = FinBud.Budget.TargetFor(name);
        ImGui.TableSetColumnIndex(2);
        ImGui.SetNextItemWidth(rolled is { IncludesChildren: true } ? 70 : -1);
        if (!_targetText.TryGetValue(name, out var text))
            text = target == null ? "" : AmountText(target.Amount);
        if (ImGui.InputText("##target-" + name, ref text, 32))
            _targetText[name] = text;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            _targetText.Remove(name);
            if (string.IsNullOrWhiteSpace(text))
            {
                FinBud.Budget.ClearTarget(name);
                SetMessage($"Cleared the target for \"{name}\".", false);
            }
            else if (TryParseAmount(text, out var amount))
            {
                string error = FinBud.Budget.SetTarget(name, amount, target?.Frequency ?? TargetFrequency.PerWeek);
                SetMessage(error == "" ? $"Target for \"{name}\" set." : error, error != "");
            }
            else
                SetMessage($"\"{text}\" isn't an amount.", true);
        }
        else if (!ImGui.IsItemActive())
            _targetText.Remove(name);
        // The box is the category's own amount; show the rolled-up total when sub-categories have targets.
        if (rolled is { IncludesChildren: true } total)
        {
            ImGui.SameLine();
            ImGui.TextDisabled($"(total {total.Weekly:0.00}/wk{(total.IsIncome ? " in" : "")})");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Own target plus all sub-categories' targets, per week.");
        }

        if (target == null)
            return;
        ImGui.TableSetColumnIndex(3);
        ImGui.SetNextItemWidth(-1);
        int freq = (int)target.Frequency;
        if (ImGui.Combo("##freq-" + name, ref freq, FinBud.Budget.FrequencyLabels, FinBud.Budget.FrequencyLabels.Length)
            && freq != (int)target.Frequency)
            FinBud.Budget.SetTarget(name, target.Amount, (TargetFrequency)freq, target.Income);
        ImGui.TableSetColumnIndex(4);
        ImGui.SetNextItemWidth(-1);
        int kind = target.Income ? 1 : 0;
        if (ImGui.Combo("##kind-" + name, ref kind, KindLabels, KindLabels.Length) && (kind == 1) != target.Income)
            FinBud.Budget.SetTarget(name, target.Amount, target.Frequency, kind == 1);
    }

    static readonly string[] KindLabels = { "Expense", "Income" };

    static void UnsavedFiltersNote()
    {
        if (DatabaseClass.FiltersHaveUnsavedEdits())
            ImGui.TextColored(new Vector4(1f, 0.75f, 0.2f, 1f), "Your unsaved filter edits will be saved too (configs.json is written).");
    }

    static string BackupNote() => $" Backup: backups/{DatabaseClass.LastBackupFolder}";

    /// <summary>Small popup: a text box prefilled with the old name, OK/Cancel, errors inline.</summary>
    static void DrawRenamePopup()
    {
        if (!ImGui.BeginPopup(RenamePopup))
            return;
        string oldName = _renaming ?? "";
        ImGui.TextUnformatted($"Rename \"{oldName}\" to:");
        ImGui.SetNextItemWidth(240);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        bool enter = ImGui.InputText("##rename", ref _renameText, 64, ImGuiInputTextFlags.EnterReturnsTrue);
        UnsavedFiltersNote();
        if (_renameError != "")
            ImGui.TextColored(ErrorColour, _renameError);
        if (ImGui.Button("OK") || enter)
        {
            string newName = _renameText.Trim();
            string error = DatabaseClass.RenameCategory(oldName, newName);
            if (error == "")
            {
                SetMessage($"Renamed \"{oldName}\" to \"{newName}\".{BackupNote()}", false);
                _renaming = null;
                ImGui.CloseCurrentPopup();
            }
            else if (DatabaseClass.LastBackupFolder != "" && error.Contains(DatabaseClass.LastBackupFolder))
            {
                // Saved only partly: the change is in place, so close and show it in the window's message line.
                SetMessage(error, true);
                _renaming = null;
                ImGui.CloseCurrentPopup();
            }
            else
                _renameError = error;
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel"))
        {
            _renaming = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    /// <summary>Modal: usage counts, "Move its transactions to" (Uncategorised first), Delete (red) / Cancel.</summary>
    static void DrawDeletePopup()
    {
        bool open = true;
        ImGui.SetNextWindowSize(new Vector2(460, 0), ImGuiCond.Appearing);
        if (!ImGui.BeginPopupModal(DeletePopup, ref open, ImGuiWindowFlags.AlwaysAutoResize))
            return;
        string name = _deleting ?? "";
        var usage = DatabaseClass.CategoryUsage(name);
        ImGui.TextUnformatted($"Delete \"{name}\"?");
        ImGui.BulletText($"{usage.Rows} transaction(s) in it or under it");
        ImGui.BulletText($"{usage.Filters} filter(s) and {usage.Overrides} hand move(s) point at it");
        ImGui.BulletText(usage.HasTarget ? "Its budget target will be removed" : "No budget target");
        if (usage.Children > 0)
            ImGui.BulletText($"{usage.Children} sub-categor{(usage.Children == 1 ? "y moves" : "ies move")} up a level");
        else
            ImGui.BulletText("Sub-categories (none here) would move up a level");

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Move its transactions to");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(200);
        if (ImGui.BeginCombo("##moveto", _deleteMoveTo ?? Uncategorised))
        {
            if (ImGui.Selectable(Uncategorised, _deleteMoveTo == null))
                _deleteMoveTo = null;
            foreach (var option in DatabaseClass.MoveToOptions(name))
            {
                if (option == name)
                    continue;
                bool selected = option == _deleteMoveTo;
                if (ImGui.Selectable(option + "###mv-" + option, selected))
                    _deleteMoveTo = option;
                if (selected)
                    ImGui.SetItemDefaultFocus();
            }
            ImGui.EndCombo();
        }
        if (_deleteMoveTo == null)
            ImGui.TextDisabled("Its filters and hand moves are removed; rows fall to the other filters, then Other.");
        else
            ImGui.TextDisabled($"Its filters and hand moves will point at \"{_deleteMoveTo}\".");
        UnsavedFiltersNote();
        if (_deleteError != "")
            ImGui.TextColored(ErrorColour, _deleteError);

        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.7f, 0.18f, 0.16f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.85f, 0.25f, 0.22f, 1f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.6f, 0.12f, 0.1f, 1f));
        bool delete = ImGui.Button("Delete");
        ImGui.PopStyleColor(3);
        if (delete)
        {
            string? moveTo = _deleteMoveTo;
            string error = DatabaseClass.DeleteCategory(name, moveTo);
            bool partlySaved = error != "" && DatabaseClass.LastBackupFolder != "" && error.Contains(DatabaseClass.LastBackupFolder);
            if (error == "" || partlySaved)
            {
                SetMessage(error != "" ? error
                    : $"Deleted \"{name}\"; its transactions {(moveTo == null ? "are uncategorised" : $"moved to \"{moveTo}\"")}.{BackupNote()}",
                    error != "");
                _deleting = null;
                ImGui.CloseCurrentPopup();
            }
            else
                _deleteError = error;
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel") || !open)
        {
            _deleting = null;
            ImGui.CloseCurrentPopup();
        }
        ImGui.EndPopup();
    }

    static void SetMessage(string message, bool isError)
    {
        _message = message;
        _messageIsError = isError;
    }

    /// <summary>A parent picker: "(top level)" then every category in tree order except <paramref name="self"/>.</summary>
    static void ParentCombo(string id, string? self, string? current, List<(string Name, int Depth)> tree, Action<string?> onPick)
    {
        if (!ImGui.BeginCombo(id, current ?? TopLevel))
            return;
        if (ImGui.Selectable(TopLevel, current == null) && current != null)
            onPick(null);
        foreach (var (name, depth) in tree)
        {
            if (name == self)
                continue;
            bool selected = name == current;
            if (ImGui.Selectable(new string(' ', depth * 4) + name + "###p-" + name, selected) && !selected)
                onPick(name);
            if (selected)
                ImGui.SetItemDefaultFocus();
        }
        ImGui.EndCombo();
    }
}
