using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VelarBrowser.Services;

namespace VelarBrowser.Views;

public partial class PasswordsWindow : Window
{
    private readonly PasswordVaultService _vault;
    private bool _unlocked;

    public PasswordsWindow(PasswordVaultService vault)
    {
        InitializeComponent();
        _vault = vault;
        BuildRows();
        UpdateLockState();
    }

    private void UpdateLockState()
    {
        LockHint.Text = _unlocked
            ? "Senhas desbloqueadas nesta janela. Ao fechar, elas ficam protegidas de novo."
            : "As senhas ficam criptografadas neste computador. Para vê-las, confirme com o PIN do Windows.";
        UnlockButton.Visibility = _unlocked ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e) => await UnlockAsync();

    private async Task<bool> UnlockAsync()
    {
        if (_unlocked) return true;
        var reason = await PasswordVaultService.HelloUnavailableReasonAsync();
        if (reason is not null)
        {
            StatusText.Text = reason;
            return false;
        }
        UnlockButton.IsEnabled = false;
        StatusText.Text = "Aguardando a confirmação do Windows…";
        var ok = await PasswordVaultService.VerifyWindowsUserAsync(
            "O Velar está tentando mostrar suas senhas. Confirme com o PIN do Windows para permitir isso.");
        UnlockButton.IsEnabled = true;
        if (!ok)
        {
            StatusText.Text = "Verificação não concluída. As senhas continuam ocultas.";
            return false;
        }
        _unlocked = true;
        StatusText.Text = "";
        UpdateLockState();
        BuildRows();
        return true;
    }

    private void BuildRows()
    {
        PasswordRows.Children.Clear();
        var entries = _vault.Entries;
        if (entries.Count == 0)
        {
            PasswordRows.Children.Add(new TextBlock
            {
                Text = "Nenhuma senha salva ainda. Quando você entrar em um site, o Velar pergunta se quer salvar a senha.",
                Foreground = (Brush)FindResource("TextSecondary"),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Margin = new Thickness(2, 12, 2, 0)
            });
            return;
        }
        foreach (var entry in entries) PasswordRows.Children.Add(BuildRow(entry));
    }

    private FrameworkElement BuildRow(SavedPassword entry)
    {
        var card = new Border
        {
            Background = (Brush)FindResource("PanelBg"),
            BorderBrush = (Brush)FindResource("Border"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 10)
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var avatar = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = (Brush)FindResource("AccentSoft"),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = entry.Initial,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("AccentText"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        grid.Children.Add(avatar);

        var info = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        info.Children.Add(new TextBlock
        {
            Text = entry.DisplayHost,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        info.Children.Add(new TextBlock
        {
            Text = entry.Username,
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextSecondary"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var value = new TextBlock
        {
            Text = _unlocked ? entry.Password : entry.MaskedPassword,
            FontSize = 11.5,
            FontFamily = new FontFamily("Consolas, Cascadia Mono"),
            Foreground = (Brush)FindResource("TextSecondary"),
            Margin = new Thickness(0, 3, 0, 0)
        };
        info.Children.Add(value);
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        var reveal = new Button
        {
            Content = _unlocked ? "Ocultar" : "Mostrar",
            Style = (Style)FindResource("ActionButton"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        var shown = _unlocked;
        reveal.Click += async (_, _) =>
        {
            if (!shown && !await UnlockAsync()) return;
            shown = !shown;
            value.Text = shown ? entry.Password : entry.MaskedPassword;
            reveal.Content = shown ? "Ocultar" : "Mostrar";
        };
        buttons.Children.Add(reveal);

        var remove = new Button
        {
            Content = "\uE74D",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 12,
            ToolTip = "Remover senha",
            Style = (Style)FindResource("IconButton")
        };
        remove.Click += async (_, _) =>
        {
            if (!await UnlockAsync()) return;
            if (MessageBox.Show(this, $"Remover a senha salva de {entry.DisplayHost}?", "Velar Browser",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _vault.Remove(entry.Id);
            BuildRows();
            StatusText.Text = "Senha removida.";
        };
        buttons.Children.Add(remove);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);

        card.Child = grid;
        return card;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }
}
