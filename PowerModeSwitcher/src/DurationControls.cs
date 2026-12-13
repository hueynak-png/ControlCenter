using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LittleTools.Shared;

namespace PowerModeSwitcher
{
    public static class DurationControls
    {
        public static StackPanel CreateDurationSelector(
            string title,
            int initialMinutes,
            int[] presetValues,
            string[] presetLabels,
            ApplePalette palette,
            Action<int> onChanged)
        {
            StackPanel container = new StackPanel();

            DockPanel header = new DockPanel();
            header.Margin = new Thickness(0, 0, 0, 7);

            TextBlock lblValue = new TextBlock();
            lblValue.Text = PowerManager.FormatMinutes(initialMinutes);
            lblValue.FontFamily = AppleControls.AppleFont;
            lblValue.FontSize = 12;
            lblValue.FontWeight = FontWeights.SemiBold;
            lblValue.Foreground = palette.AccentBlue;
            DockPanel.SetDock(lblValue, Dock.Right);
            header.Children.Add(lblValue);

            TextBlock lblTitle = new TextBlock();
            lblTitle.Text = title;
            lblTitle.FontFamily = AppleControls.AppleFont;
            lblTitle.FontSize = 12.5;
            lblTitle.Foreground = palette.TextPrimary;
            header.Children.Add(lblTitle);

            container.Children.Add(header);

            int selectedIdx = presetValues.Length;
            for (int i = 0; i < presetValues.Length; i++)
            {
                if (presetValues[i] == initialMinutes)
                {
                    selectedIdx = i;
                    break;
                }
            }

            string[] allLabels = new string[presetLabels.Length + 1];
            Array.Copy(presetLabels, allLabels, presetLabels.Length);
            allLabels[presetLabels.Length] = "自定";

            DockPanel customRow = new DockPanel();
            customRow.Margin = new Thickness(0, 8, 0, 0);
            customRow.Visibility = (selectedIdx == presetValues.Length) ? Visibility.Visible : Visibility.Collapsed;

            TextBlock lblUnit = new TextBlock();
            lblUnit.Text = "分钟（0 = 从不）";
            lblUnit.FontFamily = AppleControls.AppleFont;
            lblUnit.FontSize = 11.5;
            lblUnit.Foreground = palette.TextSecondary;
            lblUnit.VerticalAlignment = VerticalAlignment.Center;
            lblUnit.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(lblUnit, Dock.Right);
            customRow.Children.Add(lblUnit);

            Border inputBox = new Border();
            inputBox.CornerRadius = new CornerRadius(8);
            inputBox.Background = palette.InputBackground;
            inputBox.BorderBrush = palette.CardBorder;
            inputBox.BorderThickness = new Thickness(1);
            inputBox.Padding = new Thickness(8, 4, 8, 4);

            TextBox txtCustom = new TextBox();
            txtCustom.Text = initialMinutes.ToString();
            txtCustom.FontFamily = AppleControls.AppleFont;
            txtCustom.FontSize = 12.5;
            txtCustom.Foreground = palette.TextPrimary;
            txtCustom.CaretBrush = palette.AccentBlue;
            txtCustom.Background = Brushes.Transparent;
            txtCustom.BorderThickness = new Thickness(0);
            txtCustom.MaxLength = 4;
            txtCustom.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                int val;
                if (int.TryParse(txtCustom.Text.Trim(), out val) && val >= 0 && val <= 1440)
                {
                    lblValue.Text = PowerManager.FormatMinutes(val);
                    if (onChanged != null) onChanged(val);
                }
            };
            inputBox.Child = txtCustom;
            customRow.Children.Add(inputBox);

            Border seg = AppleControls.CreateSegmentedControl(allLabels, selectedIdx, palette, delegate(int idx)
            {
                if (idx < presetValues.Length)
                {
                    int val = presetValues[idx];
                    customRow.Visibility = Visibility.Collapsed;
                    lblValue.Text = PowerManager.FormatMinutes(val);
                    txtCustom.Text = val.ToString();
                    if (onChanged != null) onChanged(val);
                }
                else
                {
                    customRow.Visibility = Visibility.Visible;
                    txtCustom.Focus();
                    txtCustom.SelectAll();
                }
            });

            container.Children.Add(seg);
            container.Children.Add(customRow);
            return container;
        }
    }
}
