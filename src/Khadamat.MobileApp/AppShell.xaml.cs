using Microsoft.Maui.Controls;

namespace Khadamat.MobileApp
{
    public partial class AppShell : Shell
    {
        private readonly ViewModels.ShellViewModel _viewModel;

        public AppShell(ViewModels.ShellViewModel viewModel)
        {
            InitializeComponent();
            _viewModel = viewModel;
            BindingContext = _viewModel;

            RegisterRoutes();
            // Note: LoadSettingsAsync is called by WelcomePage.OnAppearing() — no need to duplicate here.
        }

        private void RegisterRoutes()
        {
            Routing.RegisterRoute("marketplace", typeof(Views.MarketplacePage));
            Routing.RegisterRoute("favorites", typeof(Views.FavoritesPage));
            Routing.RegisterRoute("messages", typeof(Views.MessagesPage));
            Routing.RegisterRoute("profile", typeof(Views.ProfilePage));
            Routing.RegisterRoute("login", typeof(Views.LoginPage));
            Routing.RegisterRoute("settings", typeof(Views.SettingsPage));
            Routing.RegisterRoute("categories", typeof(Views.CategoriesPage));
            Routing.RegisterRoute("my-services", typeof(Views.MyServicesPage));
            Routing.RegisterRoute("my-requests", typeof(Views.MyRequestsPage));
            Routing.RegisterRoute("provider/apply", typeof(Views.PostServicePage));
            Routing.RegisterRoute("provider/dashboard", typeof(Views.ProviderDashboardPage));
            Routing.RegisterRoute("provider/create-request", typeof(Views.CreateServicePage));
            Routing.RegisterRoute("admin/approvals", typeof(Views.ApprovalsPage));
            Routing.RegisterRoute("admin/complaints", typeof(Views.ComplaintsPage));
            Routing.RegisterRoute("support", typeof(Views.SupportPage));
            Routing.RegisterRoute("terms", typeof(Views.TermsPage));
            Routing.RegisterRoute("notifications", typeof(Views.WebContainerPage));
            Routing.RegisterRoute("search", typeof(Views.WebContainerPage));
        }

        protected override void OnNavigating(ShellNavigatingEventArgs args)
        {
            base.OnNavigating(args);

            if (args.Target != null)
            {
                var targetLoc = args.Target.Location.ToString();
                
                // Intercept Custom Flyout Navigation to prevent replacing TabBar root
                if (targetLoc.Contains("flyout_"))
                {
                    args.Cancel(); // Stop the native flyout navigation (so we don't jump to a new page without TabBar)
                    
                    // Extract the actual route
                    var actualRoute = targetLoc.Split('/').Last().Replace("flyout_", "");
                    
                    // Delay execution slightly so Shell can finish cancelling this event before we trigger a new navigation
                    MainThread.BeginInvokeOnMainThread(async () =>
                    {
                        Shell.Current.FlyoutIsPresented = false;
                        await _viewModel.NavigateCommand.ExecuteAsync(actualRoute);
                    });
                    return;
                }

                var targetPath = targetLoc.Split('?')[0];
                
                // If navigating to the Home page (either by tab click or menu)
                // and it's either the exact same location or a base navigation without params,
                // we force the WebView to return to root.
                if (targetPath.EndsWith("HomePage") || targetPath == "//" || targetPath.EndsWith("_Home"))
                {
                    // If no specific route param is provided, or navigation is to the same full location
                    if (!targetLoc.Contains("route=") || targetLoc.EndsWith("route=") || (args.Current != null && args.Current.Location.ToString() == targetLoc))
                    {
                        if (CurrentPage is Views.WebContainerPage webPage)
                        {
                            webPage.ReturnToRoot();
                        }
                    }
                }
            }
        }

        protected override bool OnBackButtonPressed()
        {
            // 0. Close Flyout if open
            if (FlyoutIsPresented)
            {
                FlyoutIsPresented = false;
                return true;
            }

            // 1. Let the current active WebContainerPage handle internal WebView / Tab routing
            if (CurrentPage is Views.WebContainerPage webPage)
            {
                return webPage.HandleBackButtonInternal();
            }

            // 2. Native MAUI Navigation Stack pop
            if (Navigation.NavigationStack.Count > 1)
            {
                Navigation.PopAsync();
                return true;
            }

            return base.OnBackButtonPressed();
        }

        public async Task HandleDeepLink(string url)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(url)) return;

                var clean = url.Trim();
                if (clean == "/" || clean == "//") return;

                // Example: khadamat://service/120 -> service/120
                var route = clean.Replace("khadamat://", "").Replace("https://khadamat.com/", "").TrimStart('/');
                if (string.IsNullOrWhiteSpace(route)) return;

                if (_viewModel?.NavigateCommand != null)
                {
                    int wait = 0;
                    while (_viewModel.IsBusy && wait < 20)
                    {
                        await Task.Delay(250);
                        wait++;
                    }
                    await _viewModel.NavigateCommand.ExecuteAsync(route);
                }
                else
                {
                    await Shell.Current.GoToAsync($"//HomePage?route={Uri.EscapeDataString(route)}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[AppShell] HandleDeepLink error: {ex.Message}");
            }
        }
    }
}
