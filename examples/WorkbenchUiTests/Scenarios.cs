using Gpx;
using Gpx.Testing;
using WorkbenchExample;
using static Gpx.AccessibilityRole;

namespace WorkbenchUiTests;

/// <summary>
/// The Workbench scenarios. Each is written once against <see cref="UiSession"/> and runs headless and (a subset) in a background real
/// window. Elements are found the way a user or a screen reader finds them: by role and accessible name.
/// </summary>
static class Scenarios
{
    /// <summary>A real action through the command palette: cmd-k, type, Enter runs "Toggle sidebar"; then the same by mouse.</summary>
    public static void PaletteRunsCommand(Wb wb)
    {
        var ui = wb.Ui;
        ui.Expect(ui.GetByLabel("Dataset name")).ToBeVisible();
        ui.Keyboard.Press("secondary-k");
        ui.Expect(wb.Palette).ToBeVisible();
        var query = wb.Palette.GetByLabel("Search commands");
        ui.Expect(query).ToBeFocused();
        query.Type("sidebar");
        ui.Expect(wb.Palette.GetByRole(ListItem)).ToHaveCount(1);
        ui.Expect(wb.Palette.GetByRole(ListItem)).ToHaveText("Toggle sidebar");
        ui.Keyboard.Press("enter");
        ui.Expect(wb.Palette).ToHaveCount(0);
        ui.Expect(ui.GetByLabel("Dataset name")).ToHaveCount(0);
        Check(!wb.S.SidebarVisible, "the command hid the sidebar");

        // By mouse: the header button opens the palette, a click on the item runs it.
        ui.GetByRole(Button, WorkbenchKeys.PaletteButton(ui.App)).Click();   // "Commands  ⌘K" on macOS, "Commands  Ctrl+K" on Windows
        wb.Palette.GetByRole(ListItem, "Toggle sidebar").Click();
        ui.Expect(wb.Palette).ToHaveCount(0);
        ui.Expect(ui.GetByLabel("Dataset name")).ToBeVisible();
        Check(wb.S.SidebarVisible, "the second run showed the sidebar again");
    }

    /// <summary>The 100,000-row grid: find a cell by role and name, edit it (double-click and keyboard), commit, cancel, jump to the last row.</summary>
    public static void GridEditCommit(Wb wb)
    {
        var ui = wb.Ui;
        ui.Expect(wb.Grid).ToBeVisible();
        string first = wb.S.Data.Customer[0], second = wb.S.Data.Customer[1];

        // Click selects the cell; Enter edits: the editor is a text input in the cell and takes focus with the old value.
        wb.Cell(first).Click();
        ui.Expect(wb.Cell(first)).ToBeSelected();
        ui.Keyboard.Press("enter");
        var editor = wb.Grid.GetByRole(TextInput);
        ui.Expect(editor).ToBeFocused();
        ui.Expect(editor).ToHaveValue(first);
        editor.Fill("Ada Lovelace Ltd");
        ui.Keyboard.Press("enter");
        ui.Expect(editor).ToHaveCount(0);
        ui.Expect(wb.Cell("Ada Lovelace Ltd")).ToBeVisible();
        ui.Expect(wb.Cell(first)).ToHaveCount(0);
        ui.Expect(wb.Grid).ToBeFocused();
        Check(wb.S.Data.Customer[0] == "Ada Lovelace Ltd" && wb.S.Edits == 1, $"state: customer[0]={wb.S.Data.Customer[0]}, edits={wb.S.Edits}");

        // Keyboard: select the Qty cell of the second row, Enter edits, Enter commits; the Total column follows.
        var qty = wb.RowOf(second).GetByRole(Cell).Nth(3);
        qty.Click();
        ui.Expect(qty).ToBeSelected();
        ui.Keyboard.Press("enter");
        ui.Expect(editor).ToBeFocused();
        editor.Fill("42");
        ui.Keyboard.Press("enter");
        ui.Expect(wb.RowOf(second).GetByRole(Cell).Nth(3)).ToHaveText("42");
        ui.Expect(wb.RowOf(second).GetByRole(Cell).Nth(5)).ToHaveText(Orders.Money((long)wb.S.Data.PriceCents[1] * 42));
        Check(wb.S.Data.Qty[1] == 42 && wb.S.Edits == 2, $"state: qty[1]={wb.S.Data.Qty[1]}, edits={wb.S.Edits}");

        // F2 edits, Escape cancels: the value stays, focus returns to the grid.
        ui.Keyboard.Press("f2");
        ui.Expect(editor).ToBeFocused();
        editor.Type("7");
        ui.Keyboard.Press("escape");
        ui.Expect(editor).ToHaveCount(0);
        ui.Expect(wb.Grid).ToBeFocused();
        ui.Expect(wb.RowOf(second).GetByRole(Cell).Nth(3)).ToHaveText("42");
        Check(wb.S.Edits == 2, "cancel did not commit");

        // The grid is virtualized: the last of 100,000 rows exists only after cmd-down scrolls to it.
        ui.Expect(wb.Cell("100,000")).ToHaveCount(0);
        ui.Keyboard.Press("secondary-down");
        ui.Expect(wb.Cell("100,000")).ToBeVisible();
        ui.Expect(wb.RowOf(wb.S.Data.Customer[Orders.Count - 1]).GetByRole(Cell).First()).ToHaveText("100,000");
    }

    /// <summary>Double-click opens the editor in the cell with the old value (focus: <see cref="DoubleClickFocusesEditor"/>).</summary>
    public static void DoubleClickOpensEditor(Wb wb)
    {
        var ui = wb.Ui;
        string first = wb.S.Data.Customer[0];
        wb.Cell(first).DoubleClick();
        var editor = wb.Grid.GetByRole(TextInput);
        ui.Expect(editor).ToBeVisible();
        ui.Expect(editor).ToHaveValue(first);
        ui.Expect(wb.Grid.GetByRole(Cell).Filter(has: ui.GetByRole(TextInput))).ToHaveCount(1);
    }

    /// <summary>After a double-click the editor, not the grid, has keyboard focus, so typing edits; Enter commits.
    /// (This failed before root's DataGrid fix: coord/issues/T-root-datagrid-dblclick-focus.md.)</summary>
    public static void DoubleClickFocusesEditor(Wb wb)
    {
        var ui = wb.Ui;
        wb.Cell(wb.S.Data.Customer[0]).DoubleClick();
        var editor = wb.Grid.GetByRole(TextInput);
        ui.Expect(editor).ToBeFocused();
        ui.Keyboard.Press("secondary-a");
        ui.Keyboard.Type("Grace Hopper GmbH");
        ui.Keyboard.Press("enter");
        ui.Expect(editor).ToHaveCount(0);
        ui.Expect(wb.Cell("Grace Hopper GmbH")).ToBeVisible();
        ui.Expect(wb.Grid).ToBeFocused();
        Check(wb.S.Data.Customer[0] == "Grace Hopper GmbH", $"customer[0]={wb.S.Data.Customer[0]}");
    }

    /// <summary>Focus returns where it was after the palette and the delete dialog close (Escape, Cancel, and a confirmed delete).</summary>
    public static void FocusRestore(Wb wb)
    {
        var ui = wb.Ui;
        // Palette over a text field: Escape closes it and the field has focus again.
        var name = ui.GetByLabel("Dataset name");
        name.Click();
        ui.Expect(name).ToBeFocused();
        ui.Keyboard.Press("secondary-k");
        ui.Expect(wb.Palette.GetByLabel("Search commands")).ToBeFocused();
        ui.Keyboard.Press("escape");
        ui.Expect(wb.Palette).ToHaveCount(0);
        ui.Expect(name).ToBeFocused();

        // Palette over the grid.
        string third = wb.S.Data.Customer[2];
        wb.Cell(third).Click();
        ui.Expect(wb.Grid).ToBeFocused();
        ui.Keyboard.Press("secondary-k");
        ui.Expect(wb.Palette).ToBeVisible();
        ui.Keyboard.Press("escape");
        ui.Expect(wb.Palette).ToHaveCount(0);
        ui.Expect(wb.Grid).ToBeFocused();

        // Delete dialog opened by its button: Cancel closes it and focus returns to the button; nothing is deleted.
        var delete = ui.GetByRole(Button, "Delete selected…");
        ui.Expect(delete).ToBeEnabled();
        delete.Click();
        var dialog = ui.GetByRole(Dialog, "Delete selected rows?");
        ui.Expect(dialog).ToBeVisible();
        dialog.GetByRole(Button, "Cancel").Click();
        ui.Expect(dialog).ToHaveCount(0);
        ui.Expect(delete).ToBeFocused();
        Check(wb.S.DeletedCount == 0, "cancel deleted nothing");

        // Escape closes it too.
        delete.Click();
        ui.Expect(dialog).ToBeVisible();
        ui.Keyboard.Press("escape");
        ui.Expect(dialog).ToHaveCount(0);
        ui.Expect(delete).ToBeFocused();

        // Confirmed through the palette's "Delete selected rows…" command: the row is gone.
        ui.Keyboard.Press("secondary-k");
        wb.Palette.GetByLabel("Search commands").Type("delete");
        wb.Palette.GetByRole(ListItem, "Delete selected rows…").Click();
        ui.Expect(dialog).ToBeVisible();
        dialog.GetByRole(Button, "Delete").Click();
        ui.Expect(dialog).ToHaveCount(0);
        ui.Expect(wb.Cell(third)).ToHaveCount(0);
        Check(wb.S.DeletedCount == 1 && wb.S.Rows.Count == Orders.Count - 1, $"deleted={wb.S.DeletedCount}, rows={wb.S.Rows.Count}");
    }

    /// <summary>TSV copy from a cell range (cmd-c) and paste of a copied cell into the filter field (cmd-v), through the private clipboard.</summary>
    public static void TsvCopyPaste(Wb wb)
    {
        var ui = wb.Ui;
        var d = wb.S.Data;
        // Range: Customer..Qty of the first three rows (click, then shift-click).
        wb.Cell(d.Customer[0]).Click();
        wb.RowOf(d.Customer[2]).GetByRole(Cell).Nth(3).Click(new ClickOptions { Modifiers = Keys.Modifiers("shift") });
        ui.Expect(wb.Grid.GetByRole(Cell).Filter(predicate: e => e.Node.Selected == true, predicateDescription: "selected")).ToHaveCount(9);
        ui.Keyboard.Press("secondary-c");
        string expected = string.Join("\n", Enumerable.Range(0, 3).Select(r => $"{d.Customer[r]}\t{Orders.Regions[d.Region[r]]}\t{d.Qty[r]}"));
        Check(ui.Clipboard.ReadText() == expected, $"clipboard TSV:\n{ui.Clipboard.ReadText()}\nexpected:\n{expected}");

        // One cell: copy, paste into the filter, and the grid shows the matching rows only.
        string customer = d.Customer[4];
        wb.Cell(customer).Click();
        ui.Keyboard.Press("secondary-c");
        Check(ui.Clipboard.ReadText() == customer, $"clipboard: {ui.Clipboard.ReadText()}");
        var filter = ui.GetByLabel("Filter customers");
        filter.Click();
        ui.Keyboard.Press("secondary-v");
        ui.Expect(filter).ToHaveValue(customer);
        int matches = Enumerable.Range(0, Orders.Count).Count(i => d.Customer[i].Contains(customer, StringComparison.OrdinalIgnoreCase));
        ui.Expect(filter).ToHaveAccessibleDescription($"{matches:N0} of {Orders.Count:N0} rows");
        Check(wb.S.Rows.Count == matches, $"rows {wb.S.Rows.Count} vs {matches}");
        ui.Expect(wb.Cell(customer)).ToBeVisible();

        // The tests own the clipboard: something written by the test is what the app pastes.
        ui.Clipboard.WriteText("Tailspin");
        filter.Fill("");
        ui.Keyboard.Press("secondary-v");
        ui.Expect(filter).ToHaveValue("Tailspin");
    }

    static void Check(bool ok, string what)
    {
        if (!ok) throw new Gpx.Testing.AssertionException("check failed: " + what);
    }
}
