using System.Windows;
using TradePet.App.ViewModels;
using TradePet.Core.Domain;
using TradePet.Core.Localization;

namespace TradePet.App.Views;

public sealed record DayCard(string Title, string Body, string Status = "", string Color = "#A9B8CB");

public partial class DayCenterWindow : Window
{
    private readonly MainViewModel _model;
    private IReadOnlyList<AlertDelivery> _alerts = [];
    private TimeSpan _offset;

    public DayCenterWindow(MainViewModel model)
    {
        InitializeComponent();
        _model = model;
    }

    public void SetBriefing(string scope, IReadOnlyList<DayCard> cards, bool alerts)
    {
        ScopeText.Text = scope;
        BriefingList.ItemsSource = cards;
        Pages.SelectedIndex = alerts ? 1 : 0;
    }

    public void SetAlerts(IReadOnlyList<AlertDelivery> alerts, int offsetSeconds)
    {
        _alerts = alerts;
        _offset = TimeSpan.FromSeconds(offsetSeconds);
        ShowFilteredAlerts();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) =>
        (Pages.SelectedIndex == 1 ? _model.ShowAlertCenterCommand : _model.ShowBriefingCommand).Execute(null);

    private void Filter_Click(object sender, RoutedEventArgs e) => ShowFilteredAlerts();

    private void ShowFilteredAlerts()
    {
        var rows = _alerts.Where(item => NoAction.IsChecked != true ||
            item.Response is null && item.Alert.Priority != AlertPriority.Informational).Select(item =>
        {
            var alert = item.Alert;
            var title = $"{item.DeliveredAtUtc.ToOffset(_offset):HH:mm:ss}   {UiText.Translate(alert.Headline)}";
            var details = string.Join("\n", alert.Facts.Select(fact =>
                (fact.Summary == alert.Headline ? "" : UiText.Translate(fact.Summary) + "  ") + UiText.Translate(fact.Detail)));
            var status = UiText.Get(item.Response switch
            {
                AlertResponse.Acknowledged => "DayAck",
                AlertResponse.Snoozed => "DaySnoozed",
                AlertResponse.Muted => "DayMuted",
                _ => alert.Priority == AlertPriority.Informational ? "DayInfo" : "DayDelivered",
            });
            return new DayCard(title, details, status, item.Response is not null ? "#77D9BC" :
                alert.Priority == AlertPriority.Critical ? "#F07B7B" : "#E5B965");
        }).ToArray();
        AlertCount.Text = rows.Length == 0 ? UiText.Get("DayEmptyAlerts") : $"{rows.Length} / {_alerts.Count}";
        AlertList.ItemsSource = rows;
    }
}
