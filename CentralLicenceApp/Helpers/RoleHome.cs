using System;
using System.Collections.Generic;
using CentralLicenceApp.Models;

namespace CentralLicenceApp.Helpers
{
    /// <summary>The page each role starts on. Roles without the dashboard start on their own page.</summary>
    public static class RoleHome
    {
        private static readonly HashSet<string> TicketRoles = new(StringComparer.OrdinalIgnoreCase) { "ClientTicket", "Ticket Admin", "Ticket Agent" };

        public static (string Action, string Controller) For(string? role) =>
            TicketRoles.Contains(role ?? "") ? ("MyTickets", "HelpDeskTicket")
            : string.Equals(role, SupportRoles.Support, StringComparison.OrdinalIgnoreCase) ? ("MyClients", "SupportCall")
            : ("Index", "Dashboard");

        public static bool IsDashboard(string? role) => For(role).Controller == "Dashboard";
    }
}
