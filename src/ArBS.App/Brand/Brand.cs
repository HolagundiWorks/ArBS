using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ArBS;

public static class Brand
{
    /// <summary>The full logo, for the unlock windows.</summary>
    public static Image Lockup()
    {
        var image = new Image
        {
            Source = (ImageSource)Application.Current.FindResource("LogoLockup"),
            Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16),
        };
        System.Windows.Automation.AutomationProperties.SetName(image, "arbs, architect's billing solution");
        return image;
    }
}
