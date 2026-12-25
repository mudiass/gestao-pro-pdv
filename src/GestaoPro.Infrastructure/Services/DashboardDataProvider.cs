using GestaoPro.Application.Services;
using GestaoPro.Contracts.Dashboard;

namespace GestaoPro.Infrastructure.Services;

public sealed class DashboardDataProvider
{
    private readonly DashboardService _dashboardService;

    public DashboardDataProvider(DashboardService dashboardService)
    {
        _dashboardService = dashboardService;
    }

    public DashboardSnapshotDto GetDashboard()
    {
        return _dashboardService.GetDashboard();
    }
}
