using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

/// <summary>The first window: which company to work on.</summary>
public static class CompanyChooser
{
    /// <summary>The chosen company's folder, or null to leave.</summary>
    public static string? Ask(string root)
    {
        string? chosen = null;
        var f = new Form("Open a company", 620) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
        f.Head(Brand.Lockup());
        f.Ok.Content = "Open";
        var list = f.Add("Companies", new ListBox { Height = 220 });
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };

        void Fill()
        {
            list.Items.Clear();
            foreach (var c in Companies.List(root))
            {
                var text = new StackPanel { Margin = new Thickness(2, 3, 2, 3) };
                text.Children.Add(new TextBlock { Text = c.Name, FontWeight = FontWeights.SemiBold });
                text.Children.Add(new TextBlock { Text = c.Found ? c.Folder : "File not found: " + c.Folder, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
                list.Items.Add(new ListBoxItem { Content = text, Tag = c, ToolTip = c.Folder });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            hint.Text = list.Items.Count == 0 ? "No company yet. Create one, or open a company file you already have." : "";
        }

        var buttons = new WrapPanel();
        void Button(string text, Action action)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) =>
            {
                try { action(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { MessageBox.Show(f, ex.Message, "ArBS"); }
            };
            buttons.Children.Add(b);
        }
        Company? Selected() => (list.SelectedItem as ListBoxItem)?.Tag as Company;
        void Take(string folder)
        {
            chosen = folder;
            f.DialogResult = true;
        }

        Button("New company", () =>
        {
            if (New(root, f) is { } folder) Take(folder);
        });
        Button("Open company file", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "ArBS company file|" + Companies.FileName, Title = "Open a company file" };
            if (dialog.ShowDialog(f) != true) return;
            if (!Path.GetFileName(dialog.FileName).Equals(Companies.FileName, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(f, $"A company file is named {Companies.FileName}.", "ArBS");
                return;
            }
            Take(Path.GetDirectoryName(dialog.FileName)!);
        });
        Button("Remove from list", () =>
        {
            if (Selected() is not { } c) return;
            if (Path.GetFullPath(c.Folder).Equals(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase) && c.Found)
            {
                MessageBox.Show(f, "This is the company in ArBS's own folder, which is always listed.", "ArBS");
                return;
            }
            if (MessageBox.Show(f, $"Remove {c.Name} from the list? Its files stay in\n{c.Folder}", "ArBS", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Companies.Forget(root, c.Folder);
            Fill();
        });
        f.Add("", buttons);
        f.Add("", hint);

        list.MouseDoubleClick += (_, _) =>
        {
            if (Selected() is { Found: true } c) Take(c.Folder);
        };
        f.Apply = () =>
        {
            if (Selected() is not { } c) return "Choose a company, or create one.";
            if (!c.Found) return "Its file is not there. Reconnect the drive, or use Open company file.";
            chosen = c.Folder;
            return null;
        };
        f.Loaded += (_, _) => list.Focus();
        Fill();
        return f.ShowDialog() == true ? chosen : null;
    }

    private static string? New(string root, Window owner)
    {
        var f = new Form("New company", 560) { Owner = owner };
        f.Ok.Content = "Create";
        var name = f.Text("Company or practice name", "");
        var parent = f.Text("Keep it in", Path.Combine(root, "Companies"));
        var browse = f.Add("", new Button { Content = "Choose folder", HorizontalAlignment = HorizontalAlignment.Left });
        browse.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Where to keep the company" };
            if (dialog.ShowDialog(f) == true) parent.Text = dialog.FolderName;
        };
        f.Note("Each company has its own folder with its file, attachments and backups. Set its GST status and details under Settings.");
        string? made = null;
        f.Apply = () =>
        {
            try
            {
                var (error, folder) = Companies.Create(root, parent.Text.Trim(), name.Text);
                if (error is null) made = folder;
                return error;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return ex.Message; }
        };
        f.Loaded += (_, _) => name.Focus();
        return f.ShowDialog() == true ? made : null;
    }
}
