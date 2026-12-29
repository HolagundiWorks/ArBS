using System.Windows;
using System.Windows.Controls;
using ArBS.Core;

namespace ArBS;

/// <summary>Asks for the password, then the authenticator code if two-step is on.</summary>
public static class Lock
{
    private static Form Dialog(string title)
    {
        var f = new Form(title, 460) { Owner = null, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        f.Ok.Content = "Unlock";
        f.Head(Brand.Lockup());
        return f;
    }

    public static Form PasswordForm(Func<string, bool> accept)
    {
        var f = Dialog("Unlock ArBS");
        var box = f.Add("Password", new PasswordBox());
        var wrong = 0;
        f.Loaded += (_, _) => box.Focus();
        f.Apply = () =>
        {
            if (box.Password.Length > 0 && accept(box.Password)) return null;
            // Each wrong try costs a little longer.
            Thread.Sleep(Math.Min(5000, 500 * ++wrong));
            box.Clear();
            return "Wrong password. If you are sure of it, the file is damaged: use a copy from the backups folder.";
        };
        return f;
    }

    public static Form CodeForm(Store store)
    {
        var f = Dialog("Two-step verification");
        f.Note("Enter the 6-digit code from your authenticator app, or one of your recovery codes.");
        var code = f.Text("Code", "");
        var wrong = 0;
        f.Loaded += (_, _) => code.Focus();
        f.Apply = () =>
        {
            if (Totp.Verify(store.Db.Security, code.Text, DateTimeOffset.UtcNow))
            {
                // Recorded so that neither an app code nor a recovery code works twice.
                try { store.Save(); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { return ex.Message; }
                return null;
            }
            Thread.Sleep(Math.Min(5000, 500 * ++wrong));
            code.Clear();
            return "That code is not right. Check the phone's clock.";
        };
        return f;
    }
}
