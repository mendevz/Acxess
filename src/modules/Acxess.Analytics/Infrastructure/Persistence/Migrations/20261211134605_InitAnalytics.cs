using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Acxess.Analytics.Infrastructure.Persistence.Migrations
{
    // Spec 001. Views expose IDs, dates, amounts and flags only: no names, phones, emails, photos or owner free text.
    // They read other modules' tables at database level; ownership chaining (all schemas owned by dbo) lets
    // analytics_reader read the views without any right on those tables.
    /// <inheritdoc />
    public partial class InitAnalytics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema("Analytics");

            // OwnerKey: the admin user created with the gym (first UserNumber), so branches of one owner can be grouped.
            migrationBuilder.Sql("""
                CREATE VIEW Analytics.tenants AS
                SELECT t.IdTenant,
                       (SELECT MIN(tu.UserNumber) FROM [Identity].TenantsUsers tu WHERE tu.IdTenant = t.IdTenant) AS OwnerKey,
                       t.IsActive,
                       t.CreatedAt,
                       t.TimeZoneId
                FROM [Identity].Tenants t;
                """);

            migrationBuilder.Sql("""
                CREATE VIEW Analytics.members AS
                SELECT m.IdTenant,
                       t.OwnerKey,
                       m.IdMember,
                       m.IsDeleted,
                       m.CreatedAt,
                       CAST(CASE WHEN NULLIF(LTRIM(m.Phone), '') IS NULL THEN 0 ELSE 1 END AS bit) AS has_phone,
                       CAST(CASE WHEN NULLIF(LTRIM(m.Email), '') IS NULL THEN 0 ELSE 1 END AS bit) AS has_email,
                       CAST(CASE WHEN NULLIF(LTRIM(m.PhotoUrl), '') IS NULL THEN 0 ELSE 1 END AS bit) AS has_photo
                FROM Membership.Members m
                JOIN Analytics.tenants t ON t.IdTenant = m.IdTenant;
                """);

            migrationBuilder.Sql("""
                CREATE VIEW Analytics.subscriptions AS
                SELECT s.IdTenant,
                       t.OwnerKey,
                       s.IdSubscription,
                       s.IdMemberOwner,
                       s.IdSellingPlan,
                       s.StartDate,
                       s.EndDate,
                       s.PriceSnapshot,
                       s.CreatedAt,
                       CAST(CASE WHEN s.CancelledAt IS NULL THEN 0 ELSE 1 END AS bit) AS is_cancelled,
                       s.CancelledAt,
                       (SELECT COUNT(*) FROM Membership.SubscriptionMembers sm WHERE sm.IdSubscription = s.IdSubscription) AS member_count
                FROM Membership.Subscriptions s
                JOIN Analytics.tenants t ON t.IdTenant = s.IdTenant;
                """);

            migrationBuilder.Sql("""
                CREATE VIEW Analytics.subscription_members AS
                SELECT sm.IdTenant,
                       t.OwnerKey,
                       sm.IdSubscription,
                       sm.IdMember,
                       sm.Owner
                FROM Membership.SubscriptionMembers sm
                JOIN Analytics.tenants t ON t.IdTenant = sm.IdTenant;
                """);

            migrationBuilder.Sql("""
                CREATE VIEW Analytics.subscription_addons AS
                SELECT sa.IdTenant,
                       t.OwnerKey,
                       sa.IdSubscription,
                       sa.IdAddOn,
                       sa.PriceSnapshot
                FROM Membership.SubscriptionAddOns sa
                JOIN Analytics.tenants t ON t.IdTenant = sa.IdTenant;
                """);

            // No plan name: owners type it. DurationUnit is the DurationSubscriptionUnit enum as int.
            migrationBuilder.Sql("""
                CREATE VIEW Analytics.selling_plans AS
                SELECT p.IdTenant,
                       t.OwnerKey,
                       p.IdSellingPlan,
                       p.TotalMembers,
                       p.DurationInValue,
                       p.DurationUnit,
                       p.Price,
                       p.IsActive
                FROM Catalog.SellingPlans p
                JOIN Analytics.tenants t ON t.IdTenant = p.IdTenant;
                """);

            migrationBuilder.Sql("""
                CREATE VIEW Analytics.addons AS
                SELECT a.IdTenant,
                       t.OwnerKey,
                       a.IdAddOn,
                       a.Price,
                       a.IsVisit,
                       a.IsActive
                FROM Catalog.AddOns a
                JOIN Analytics.tenants t ON t.IdTenant = a.IdTenant;
                """);

            // One row per membership that follows a previous one of the same member (group plans count for every member).
            // days_gap < 0: bought before the previous coverage expired.
            migrationBuilder.Sql("""
                CREATE VIEW Analytics.renewals AS
                WITH member_subscriptions AS (
                    SELECT sm.IdTenant,
                           sm.IdMember,
                           s.IdSubscription,
                           s.CreatedAt,
                           s.StartDate,
                           -- Coverage end of everything bought before, owned or as beneficiary (memberships can overlap).
                           MAX(s.EndDate) OVER (PARTITION BY sm.IdMember ORDER BY s.CreatedAt, s.IdSubscription
                                                ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING) AS PreviousEndDate
                    FROM Membership.SubscriptionMembers sm
                    JOIN Membership.Subscriptions s ON s.IdSubscription = sm.IdSubscription
                    WHERE s.CancelledAt IS NULL
                )
                SELECT ms.IdTenant,
                       t.OwnerKey,
                       ms.IdMember,
                       ms.IdSubscription,
                       ms.CreatedAt,
                       ms.StartDate,
                       ms.PreviousEndDate,
                       -- From CreatedAt, not StartDate: an early or grace-period renewal starts on the previous EndDate.
                       DATEDIFF(day, ms.PreviousEndDate, ms.CreatedAt) AS days_gap
                FROM member_subscriptions ms
                JOIN Analytics.tenants t ON t.IdTenant = ms.IdTenant
                WHERE ms.PreviousEndDate IS NOT NULL;
                """);

            // Logins are added to this role by Ansible (infrastructure/ansible/analytics-access.yml).
            migrationBuilder.Sql("CREATE ROLE analytics_reader;");
            migrationBuilder.Sql("GRANT SELECT ON SCHEMA::Analytics TO analytics_reader;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // DROP ROLE fails while a login is still a member: remove members first (runbook).
            migrationBuilder.Sql("DROP ROLE analytics_reader;");
            migrationBuilder.Sql("DROP VIEW Analytics.renewals;");
            migrationBuilder.Sql("DROP VIEW Analytics.addons;");
            migrationBuilder.Sql("DROP VIEW Analytics.selling_plans;");
            migrationBuilder.Sql("DROP VIEW Analytics.subscription_addons;");
            migrationBuilder.Sql("DROP VIEW Analytics.subscription_members;");
            migrationBuilder.Sql("DROP VIEW Analytics.subscriptions;");
            migrationBuilder.Sql("DROP VIEW Analytics.members;");
            migrationBuilder.Sql("DROP VIEW Analytics.tenants;");
        }
    }
}
