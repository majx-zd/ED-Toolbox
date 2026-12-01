using System;
using System.Collections.Generic;
using System.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>Where an engineer is and what it takes to reach them (community data: Inara, ED wiki).</summary>
    public class EngineerInfo
    {
        public string Name;
        public bool OnFoot;
        public string System, Base, Region = "Bubble";
        public string Discover;                 // how you learn about them
        public string Meet;                     // invitation requirement
        public string RankCategory;             // when the meeting needs a rank (Combat, Trade, Explore, Empire, Federation)
        public int RankNeeded = -1;
        public string Unlock;                   // ship engineers: what to donate on the first visit
        public string UnlockItem;
        public int UnlockQty;
        public string Referral;                 // on-foot engineers: what reveals the next engineer
        public string ReferralItem;
        public int ReferralQty;

        public static readonly List<EngineerInfo> All = new List<EngineerInfo>
        {
            // ---------------- ship engineers, the bubble
            new EngineerInfo { Name = "Felicity Farseer", System = "Deciat", Base = "Farseer Inc", Discover = "Public knowledge", Meet = "Exploration rank Scout", RankCategory = "Explore", RankNeeded = 2, Unlock = "Donate 1 Meta-Alloys", UnlockItem = "Meta-Alloys", UnlockQty = 1 },
            new EngineerInfo { Name = "Elvira Martuuk", System = "Khun", Base = "Long Sight Base", Discover = "Public knowledge", Meet = "Travel 300 ly from your starting system", Unlock = "Donate 3 Soontill Relics", UnlockItem = "Soontill Relics", UnlockQty = 3 },
            new EngineerInfo { Name = "The Dweller", System = "Wyrd", Base = "Black Hide", Discover = "Public knowledge", Meet = "Deal with 5 black markets", Unlock = "Donate 500,000 cr" },
            new EngineerInfo { Name = "Liz Ryder", System = "Eurybia", Base = "Demolition Unlimited", Discover = "Public knowledge", Meet = "Friendly with Eurybia Blue Mafia", Unlock = "Donate 200 Landmines", UnlockItem = "Landmines", UnlockQty = 200 },
            new EngineerInfo { Name = "Tod \"The Blaster\" McQuinn", System = "Wolf 397", Base = "Trophy Camp", Discover = "Public knowledge", Meet = "Earn 15 bounty vouchers", Unlock = "Hand in 100,000 cr of bounty vouchers" },
            new EngineerInfo { Name = "Zacariah Nemo", System = "Yoru", Base = "Nemo Cyber Party Base", Discover = "From Elvira Martuuk", Meet = "Invitation from the Party of Yoru", Unlock = "Donate 25 Xihe Companions", UnlockItem = "Xihe Companions", UnlockQty = 25 },
            new EngineerInfo { Name = "Lei Cheung", System = "Laksak", Base = "Trader's Rest", Discover = "From The Dweller", Meet = "Trade at 50 different markets", Unlock = "Donate 200 Gold", UnlockItem = "Gold", UnlockQty = 200 },
            new EngineerInfo { Name = "Hera Tani", System = "Kuwemaki", Base = "The Jet's Hole", Discover = "From Liz Ryder", Meet = "Empire rank Outsider", RankCategory = "Empire", RankNeeded = 1, Unlock = "Donate 50 Kamitra Cigars", UnlockItem = "Kamitra Cigars", UnlockQty = 50 },
            new EngineerInfo { Name = "Juri Ishmaak", System = "Giryak", Base = "Pater's Memorial", Discover = "From Felicity Farseer", Meet = "Earn 50 combat bonds", Unlock = "Hand in 100,000 cr of combat bonds" },
            new EngineerInfo { Name = "Selene Jean", System = "Kuk", Base = "Prospector's Rest", Discover = "From Tod McQuinn", Meet = "Mine 500 t of ore", Unlock = "Donate 10 Painite", UnlockItem = "Painite", UnlockQty = 10 },
            new EngineerInfo { Name = "Marco Qwent", System = "Sirius", Base = "Qwent Research Base", Discover = "From Elvira Martuuk", Meet = "Invitation from Sirius Corporation (Sirius permit)", Unlock = "Donate 25 Modular Terminals", UnlockItem = "Modular Terminals", UnlockQty = 25 },
            new EngineerInfo { Name = "Ram Tah", System = "Meene", Base = "Phoenix Base", Discover = "From Lei Cheung", Meet = "Exploration rank Surveyor", RankCategory = "Explore", RankNeeded = 3, Unlock = "Donate 50 Classified Scan Databanks", UnlockItem = "Classified Scan Databanks", UnlockQty = 50 },
            new EngineerInfo { Name = "Broo Tarquin", System = "Muang", Base = "Broo's Legacy", Discover = "From Hera Tani", Meet = "Combat rank Competent", RankCategory = "Combat", RankNeeded = 3, Unlock = "Donate 50 Fujin Tea", UnlockItem = "Fujin Tea", UnlockQty = 50 },
            new EngineerInfo { Name = "Colonel Bris Dekker", System = "Sol", Base = "Dekker's Yard", Discover = "From Juri Ishmaak", Meet = "Friendly with the Federation (Sol permit)", Unlock = "Hand in 1,000,000 cr of combat bonds" },
            new EngineerInfo { Name = "Didi Vatermann", System = "Leesti", Base = "Vatermann LLC", Discover = "From Selene Jean", Meet = "Trade rank Merchant", RankCategory = "Trade", RankNeeded = 4, Unlock = "Donate 50 Lavian Brandy", UnlockItem = "Lavian Brandy", UnlockQty = 50 },
            new EngineerInfo { Name = "Professor Palin", System = "Arque", Base = "Abel Laboratory", Discover = "From Marco Qwent", Meet = "Travel 5,000 ly from your starting system", Unlock = "Donate 25 Sensor Fragments", UnlockItem = "Sensor Fragments", UnlockQty = 25 },
            new EngineerInfo { Name = "Lori Jameson", System = "Shinrarta Dezhra", Base = "Jameson Base", Discover = "From Marco Qwent", Meet = "Combat rank Dangerous (Shinrarta Dezhra permit)", RankCategory = "Combat", RankNeeded = 6, Unlock = "Donate 25 Kongga Ale", UnlockItem = "Kongga Ale", UnlockQty = 25 },
            new EngineerInfo { Name = "Tiana Fortune", System = "Achenar", Base = "Fortune's Loss", Discover = "From Hera Tani", Meet = "Friendly with the Empire (Achenar permit)", Unlock = "Donate 50 Decoded Emission Data", UnlockItem = "Decoded Emission Data", UnlockQty = 50 },
            new EngineerInfo { Name = "The Sarge", System = "Beta-3 Tucani", Base = "The Beach", Discover = "From Juri Ishmaak", Meet = "Federal Navy rank Midshipman", RankCategory = "Federation", RankNeeded = 3, Unlock = "Donate 50 Aberrant Shield Pattern Analysis", UnlockItem = "Aberrant Shield Pattern Analysis", UnlockQty = 50 },
            new EngineerInfo { Name = "Bill Turner", System = "Alioth", Base = "Turner Metallics Inc", Discover = "From Selene Jean", Meet = "Friendly with the Alliance (Alioth permit)", Unlock = "Donate 50 Bromellite", UnlockItem = "Bromellite", UnlockQty = 50 },
            new EngineerInfo { Name = "Chloe Sedesi", System = "Shenve", Base = "Cinder Dock", Discover = "From Marco Qwent", Meet = "Travel 5,000 ly from your starting system", Unlock = "Donate 25 Sensor Fragments", UnlockItem = "Sensor Fragments", UnlockQty = 25 },
            // ---------------- ship engineers, Colonia
            new EngineerInfo { Name = "Mel Brandon", System = "Luchtaine", Base = "The Brig", Region = "Colonia", Discover = "From Elvira Martuuk", Meet = "Invitation from the Colonia Council (Friendly)", Unlock = "Hand in 100,000 cr of bounty vouchers" },
            new EngineerInfo { Name = "Etienne Dorn", System = "Los", Base = "Kraken's Retreat", Region = "Colonia", Discover = "From Liz Ryder", Meet = "Trade rank Dealer", RankCategory = "Trade", RankNeeded = 3, Unlock = "Donate 25 Occupied Escape Pods", UnlockItem = "Occupied Escape Pod", UnlockQty = 25 },
            new EngineerInfo { Name = "Marsha Hicks", System = "Tir", Base = "The Watchtower", Region = "Colonia", Discover = "From The Dweller", Meet = "Exploration rank Surveyor", RankCategory = "Explore", RankNeeded = 3, Unlock = "Mine 10 Osmium", UnlockItem = "Osmium", UnlockQty = 10 },
            new EngineerInfo { Name = "Petra Olmanova", System = "Asura", Base = "Sanctuary", Region = "Colonia", Discover = "From Tod McQuinn", Meet = "Combat rank Expert", RankCategory = "Combat", RankNeeded = 4, Unlock = "Donate 200 Progenitor Cells", UnlockItem = "Progenitor Cells", UnlockQty = 200 },
            // ---------------- on-foot engineers
            new EngineerInfo { Name = "Domino Green", OnFoot = true, System = "Orishis", Base = "The Jackrabbit", Discover = "Public knowledge", Meet = "Travel 100 ly in shuttles", Referral = "5 Push → Kit Fowler", ReferralItem = "Push", ReferralQty = 5 },
            new EngineerInfo { Name = "Hero Ferrari", OnFoot = true, System = "Siris", Base = "Nevermore Terrace", Discover = "Public knowledge", Meet = "Complete 10 low threat on-foot conflict zones", Referral = "5 Settlement Defence Plans → Wellington Beck", ReferralItem = "Settlement Defence Plans", ReferralQty = 5 },
            new EngineerInfo { Name = "Jude Navarro", OnFoot = true, System = "Aurai", Base = "Marshall's Drift", Discover = "Public knowledge", Meet = "Complete 10 restore or reactivation missions", Referral = "5 Genetic Repair Meds → Terra Velasquez", ReferralItem = "Genetic Repair Meds", ReferralQty = 5 },
            new EngineerInfo { Name = "Kit Fowler", OnFoot = true, System = "Capoya", Base = "The Last Call", Discover = "From Domino Green", Meet = "Sell 10 Opinion Polls to bartenders", Referral = "5 Surveillance Equipment → Yarden Bond", ReferralItem = "Surveillance Equipment", ReferralQty = 5 },
            new EngineerInfo { Name = "Terra Velasquez", OnFoot = true, System = "Shou Xing", Base = "Rascal's Choice", Discover = "From Jude Navarro", Meet = "Complete 6 covert theft or heist missions", Referral = "15 Financial Projections → Oden Geiger", ReferralItem = "Financial Projections", ReferralQty = 15 },
            new EngineerInfo { Name = "Wellington Beck", OnFoot = true, System = "Jolapa", Base = "Beck Facility", Discover = "From Hero Ferrari", Meet = "Sell 15 Multimedia Entertainment, Classic Entertainment or Cat Media to bartenders", Referral = "5 Insight Entertainment Suites → Uma Laszlo", ReferralItem = "Insight Entertainment Suite", ReferralQty = 5 },
            new EngineerInfo { Name = "Uma Laszlo", OnFoot = true, System = "Xuane", Base = "Laszlo's Resolve", Discover = "From Wellington Beck", Meet = "Unfriendly or worse with Sirius Corporation" },
            new EngineerInfo { Name = "Yarden Bond", OnFoot = true, System = "Bayan", Base = "Salamander Bank", Discover = "From Kit Fowler", Meet = "Sell 8 Smear Campaign Plans to bartenders" },
            new EngineerInfo { Name = "Oden Geiger", OnFoot = true, System = "Candiaei", Base = "Ankh's Promise", Discover = "From Terra Velasquez", Meet = "Sell 20 Biological Sample, Employee Genetic Data or Genetic Research to bartenders" },
            new EngineerInfo { Name = "Baltanos", OnFoot = true, System = "Deriso", Base = "The Divine Apparatus", Region = "Colonia", Discover = "Public knowledge", Meet = "Friendly with the Colonia Council", Referral = "10 Faction Associates → Yi Shen", ReferralItem = "Faction Associates", ReferralQty = 10 },
            new EngineerInfo { Name = "Rosa Dayette", OnFoot = true, System = "Kojeara", Base = "Rosa's Shop", Region = "Colonia", Discover = "Public knowledge", Meet = "Sell 10 Culinary or Cocktail Recipes in Colonia", Referral = "10 Manufacturing Instructions → Yi Shen", ReferralItem = "Manufacturing Instructions", ReferralQty = 10 },
            new EngineerInfo { Name = "Eleanor Bresa", OnFoot = true, System = "Desy", Base = "Bresa Modifications", Region = "Colonia", Discover = "Public knowledge", Meet = "Complete 10 on-foot conflict zones in Colonia", Referral = "Provides a referral towards Yi Shen" },
            new EngineerInfo { Name = "Yi Shen", OnFoot = true, System = "Einheriar", Base = "Eidolon Hold", Region = "Colonia", Discover = "Referrals from the other Colonia on-foot engineers", Meet = "Get the referrals from Baltanos, Eleanor Bresa and Rosa Dayette" },
        };

        public static EngineerInfo Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return All.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? All.FirstOrDefault(e => Simplify(e.Name) == Simplify(name));
        }

        private static string Simplify(string n) => new string((n ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant().Replace("theblaster", "");
    }
}
