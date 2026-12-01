using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using EDEngineer.Outfitting.Engine;
using static EDToolbox.Kit;

namespace EDToolbox
{
    public static class ColonisationPages
    {
        public static Page Group() => new GroupPage("Colonisation", new List<(string, string, Func<Page>)>
        {
            ("planner", "System planner", () => new ColonyPlannerPage()),
            ("haul", "Haul lists", () => new HaulListsPage()),
            ("construction", "Construction", () => new ColonyPage()),
            ("frontier", "Frontier account", () => new FrontierPage())
        });
    }

    // ====================================================================== Frontier account

    /// <summary>Connect your Frontier account (Companion API): profile, docked market and fleet carrier straight from Frontier.</summary>
    public class FrontierPage : Page
    {
        private readonly ContentControl body = new ContentControl();
        private string subtitle = "";
        public override string Title => "Frontier account";
        public override string Subtitle => subtitle;

        public FrontierPage()
        {
            Content = Scroll(body);
            Live(Build, f => FrontierApi.Instance.Changed += f);
        }

        public void ShowSearch(string text) { }

        private void Build()
        {
            var api = FrontierApi.Instance;
            subtitle = api.Connected ? $"Connected{(api.Commander != null ? " as CMDR " + api.Commander : "")}" : "Not connected";
            NotifyHeader();
            var left = new StackPanel { Spacing = 14 };
            left.Children.Add(Card(Setup(api), 18));
            var right = new StackPanel { Spacing = 14 };
            if (api.Connected)
            {
                right.Children.Add(Card(ProfileCard(api), 18));
                right.Children.Add(Card(CarrierCard(api), 18));
                if (api.Market != null) right.Children.Add(Card(MarketCard(api), 18));
            }
            else right.Children.Add(Card(V(8, CardHeader("What you get"),
                T("• Your commander, credits, ship and location straight from Frontier, even when the game isn't running\n• Your fleet carrier's full cargo, fuel and balance (handy for colonisation hauling: the planner counts it)\n• The market of the station you're docked at\n\nYour journals keep working without this: connecting only adds data the journals don't have.", 12.5, Look.Text)), 18));
            body.Content = Cols("*,*", 16, left, right);
        }

        private Control Setup(FrontierApi api)
        {
            var p = V(10, CardHeader("Connect", "Frontier login (OAuth), the same way EDMC and other tools do it"));
            p.Children.Add(T("1.  Frontier only lets registered apps log in. Create your own (free) client in Frontier's Developer Zone: log in, create a client with the scopes \"auth\" and \"capi\", and use this redirect URI:", 12.5, Look.Text));
            var uri = Hz(8, T(FrontierApi.RedirectUri, 13, Look.AccentText, FontWeight.SemiBold, false), Btn("Copy", () => Copy(p, FrontierApi.RedirectUri), BtnKind.Ghost));
            p.Children.Add(uri);
            var dz = Btn("Open the Developer Zone", () => Kit.Open("https://user.frontierstore.net/developer"), BtnKind.Soft);
            dz.HorizontalAlignment = HorizontalAlignment.Left;
            p.Children.Add(dz);
            p.Children.Add(T("2.  Paste the Client ID it gives you (Frontier may take a while to activate a new client):", 12.5, Look.Text));
            var id = Input("Client ID", api.ClientId);
            id.LostFocus += (s, e) => api.ClientId = id.Text;
            p.Children.Add(id);
            p.Children.Add(T("3.  Connect: your browser opens Frontier's login page; after you allow access it comes back here by itself.", 12.5, Look.Text));
            var connect = Btn(api.Connected ? "Connect again" : "Connect to Frontier", () =>
            {
                api.ClientId = id.Text;
                try
                {
                    Kit.Open(api.BeginLogin());
                }
                catch (Exception ex)
                {
                    subtitle = ex.Message;
                    NotifyHeader();
                }
            }, BtnKind.Primary);
            var row = Hz(8, connect);
            if (api.Connected)
            {
                row.Children.Add(Btn("Refresh data", async () => await api.FetchAllAsync(), BtnKind.Soft));
                row.Children.Add(Btn("Disconnect", api.Disconnect, BtnKind.Ghost));
            }

            p.Children.Add(row);
            var paste = Input("If the browser doesn't come back: paste the address it ends on", null);
            var finish = Btn("Finish login", async () => await api.CompleteLogin(paste.Text), BtnKind.Soft);
            p.Children.Add(Dock(finish, paste));
            if (!string.IsNullOrEmpty(api.Status)) p.Children.Add(T(api.Status, 12, api.Status.StartsWith("Connected") || api.Status.StartsWith("Updated") ? Look.Good : Look.Warn, FontWeight.Medium));
            if (api.AuthorizedAt.HasValue) p.Children.Add(Kit.Dim($"Logged in {api.AuthorizedAt.Value.ToLocalTime():d MMM HH:mm}. Frontier makes you log in again after 25 days.", 11));
            p.Children.Add(Kit.Dim("Your login is stored only on this PC (%APPDATA%\\ED Toolbox\\frontier.json). ED Toolbox only reads data; it can't change anything in your account.", 11));
            return p;
        }

        private static string S(Newtonsoft.Json.Linq.JToken t) => t?.Type == Newtonsoft.Json.Linq.JTokenType.Null ? null : (string)t;

        private static Control Fact(string k, string v) => string.IsNullOrEmpty(v) ? null : Cols("130,*", 8, T(k, 12, Look.Dim, FontWeight.Normal, false), T(v, 12.5, Look.Text, FontWeight.Medium));

        private static Control Facts(params Control[] rows)
        {
            var p = V(3);
            foreach (var r in rows.Where(r => r != null)) p.Children.Add(r);
            return p;
        }

        private Control ProfileCard(FrontierApi api)
        {
            var c = api.Profile?["commander"];
            var p = V(8, CardHeader("Commander", api.Fetched.HasValue ? $"from Frontier · {api.Fetched:HH:mm}" : "not read yet"));
            if (c == null)
            {
                p.Children.Add(Kit.Dim("No profile yet: press Refresh data.", 12));
                return p;
            }

            p.Children.Add(Facts(
                Fact("Name", S(c["name"])),
                Fact("Credits", (long?)c["credits"] is long cr ? $"{cr:N0} cr" : null),
                Fact("Debt", (long?)c["debt"] is long d && d > 0 ? $"{d:N0} cr" : null),
                Fact("System", S(api.Profile["lastSystem"]?["name"])),
                Fact("Docked at", (bool?)c["docked"] == true ? S(api.Profile["lastStarport"]?["name"]) : "not docked"),
                Fact("Ship", S(api.Profile["ship"]?["shipName"]) is string sn && sn.Length > 0 ? $"{sn} ({S(api.Profile["ship"]?["name"])})" : S(api.Profile["ship"]?["name"]))));
            return p;
        }

        private Control CarrierCard(FrontierApi api)
        {
            var fc = api.Carrier;
            var p = V(8, CardHeader("Fleet carrier"));
            if (fc == null)
            {
                p.Children.Add(Kit.Dim("No carrier on this account (or Frontier didn't return it).", 12));
                return p;
            }

            var name = S(fc["name"]?["vanityName"]);
            try
            {
                if (name != null && name.Length % 2 == 0 && name.All(Uri.IsHexDigit)) name = System.Text.Encoding.UTF8.GetString(Convert.FromHexString(name));
            }
            catch
            {
                // plain text name
            }

            p.Children.Add(Facts(
                Fact("Name", name),
                Fact("Callsign", S(fc["name"]?["callsign"])),
                Fact("Location", S(fc["currentStarSystem"])),
                Fact("Fuel", (int?)fc["fuel"] is int f ? $"{f:N0} t tritium" : null),
                Fact("Balance", (long?)fc["balance"] is long b ? $"{b:N0} cr" : null),
                Fact("Cargo", $"{FrontierApi.Instance.CarrierCargo().Values.Sum():N0} t")));
            foreach (var kv in api.CarrierCargo().OrderByDescending(x => x.Value).Take(25))
                p.Children.Add(Dock(T($"{kv.Value:N0} t", 12, Look.AccentText, FontWeight.SemiBold, false), T(kv.Key, 12, Look.Text, FontWeight.Normal, false)));
            return p;
        }

        private Control MarketCard(FrontierApi api)
        {
            var m = api.Market;
            var p = V(6, CardHeader("Docked market", S(m["name"])));
            foreach (var c in (m["commodities"] as Newtonsoft.Json.Linq.JArray ?? new Newtonsoft.Json.Linq.JArray()).OfType<Newtonsoft.Json.Linq.JObject>().Where(c => (int?)c["stock"] > 0).OrderBy(c => S(c["locName"])).Take(40))
                p.Children.Add(Dock(T($"{(int?)c["buyPrice"]:N0} cr · {(int?)c["stock"]:N0}", 12, Look.Dim, FontWeight.Normal, false), T(S(c["locName"]) ?? S(c["name"]), 12, Look.Text, FontWeight.Normal, false)));
            return p;
        }
    }
}
