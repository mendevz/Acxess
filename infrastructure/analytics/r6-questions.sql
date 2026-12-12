-- Spec 001, R6: the first usage questions, answered with the Analytics views only.
-- Run: infrastructure/scripts/analytics-sql.sh -i infrastructure/analytics/r6-questions.sql
-- Dates are stored in UTC. A "member" row is one person; group plans count every member.
SET NOCOUNT ON;

PRINT '1. Active members per gym (now, same rule as Subscription.IsActive)';
SELECT s.IdTenant, s.OwnerKey, COUNT(DISTINCT sm.IdMember) AS active_members
FROM Analytics.subscriptions s
JOIN Analytics.subscription_members sm ON sm.IdSubscription = s.IdSubscription
JOIN Analytics.members m ON m.IdMember = sm.IdMember AND m.IsDeleted = 0
WHERE s.is_cancelled = 0
  AND s.EndDate >= GETUTCDATE()
GROUP BY s.IdTenant, s.OwnerKey
ORDER BY s.IdTenant;

PRINT '2. Renewals per month';
SELECT IdTenant, FORMAT(CreatedAt, 'yyyy-MM') AS month, COUNT(*) AS renewals
FROM Analytics.renewals
GROUP BY IdTenant, FORMAT(CreatedAt, 'yyyy-MM')
ORDER BY IdTenant, month;

PRINT '3. Days between expiry and renewal';
SELECT IdTenant, bucket, COUNT(*) AS renewals, MIN(days_gap) AS min_days, MAX(days_gap) AS max_days
FROM (
    SELECT IdTenant, days_gap,
           -- Exact times, not days_gap: a renewal on the expiry day can be before or after the expiry.
           CASE WHEN CreatedAt <= PreviousEndDate THEN '1. before expiry'
                WHEN CreatedAt <= DATEADD(day, 3, PreviousEndDate) THEN '2. up to 3 days (grace)'
                WHEN CreatedAt <= DATEADD(day, 30, PreviousEndDate) THEN '3. up to 30 days'
                ELSE '4. over 30 days' END AS bucket
    FROM Analytics.renewals
) r
GROUP BY IdTenant, bucket
ORDER BY IdTenant, bucket;

PRINT '4. Members who did not come back (coverage ended more than 3 grace days ago), by month they lapsed';
WITH last_coverage AS (
    SELECT sm.IdTenant, sm.IdMember, MAX(s.EndDate) AS LastEndDate
    FROM Analytics.subscription_members sm
    JOIN Analytics.subscriptions s ON s.IdSubscription = sm.IdSubscription
    WHERE s.is_cancelled = 0
    GROUP BY sm.IdTenant, sm.IdMember
)
SELECT IdTenant, FORMAT(LastEndDate, 'yyyy-MM') AS lapsed_month, COUNT(*) AS members_not_back
FROM last_coverage
WHERE LastEndDate < DATEADD(day, -3, GETUTCDATE())
GROUP BY IdTenant, FORMAT(LastEndDate, 'yyyy-MM')
ORDER BY IdTenant, lapsed_month;

PRINT '5a. Plans sold (DurationUnit is the DurationSubscriptionUnit enum)';
SELECT s.IdTenant, s.IdSellingPlan, p.DurationInValue, p.DurationUnit, p.TotalMembers,
       COUNT(*) AS sold, SUM(s.PriceSnapshot) AS revenue
FROM Analytics.subscriptions s
LEFT JOIN Analytics.selling_plans p ON p.IdSellingPlan = s.IdSellingPlan
WHERE s.is_cancelled = 0
GROUP BY s.IdTenant, s.IdSellingPlan, p.DurationInValue, p.DurationUnit, p.TotalMembers
ORDER BY s.IdTenant, sold DESC;

PRINT '5b. Add-ons sold';
SELECT sa.IdTenant, sa.IdAddOn, a.IsVisit, COUNT(*) AS sold, SUM(sa.PriceSnapshot) AS revenue
FROM Analytics.subscription_addons sa
JOIN Analytics.subscriptions s ON s.IdSubscription = sa.IdSubscription AND s.is_cancelled = 0
LEFT JOIN Analytics.addons a ON a.IdAddOn = sa.IdAddOn
GROUP BY sa.IdTenant, sa.IdAddOn, a.IsVisit
ORDER BY sa.IdTenant, sold DESC;

PRINT '6. Share of members with phone, email and photo';
SELECT IdTenant, COUNT(*) AS members,
       CAST(100.0 * SUM(CAST(has_phone AS int)) / COUNT(*) AS decimal(5, 1)) AS pct_phone,
       CAST(100.0 * SUM(CAST(has_email AS int)) / COUNT(*) AS decimal(5, 1)) AS pct_email,
       CAST(100.0 * SUM(CAST(has_photo AS int)) / COUNT(*) AS decimal(5, 1)) AS pct_photo
FROM Analytics.members
WHERE IsDeleted = 0
GROUP BY IdTenant
ORDER BY IdTenant;

PRINT '7. When owners register members (gym local time: weekday and hour)';
-- shortcut: only America/Mexico_City is converted (UTC-6, no DST since 2022); other zones stay in UTC. Map more zones when a gym needs it.
SELECT m.IdTenant, t.TimeZoneId, DATENAME(weekday, l.LocalCreatedAt) AS weekday, DATEPART(hour, l.LocalCreatedAt) AS hour,
       COUNT(*) AS members_registered
FROM Analytics.members m
JOIN Analytics.tenants t ON t.IdTenant = m.IdTenant
CROSS APPLY (SELECT CASE WHEN t.TimeZoneId = 'America/Mexico_City' THEN DATEADD(hour, -6, m.CreatedAt) ELSE m.CreatedAt END AS LocalCreatedAt) l
GROUP BY m.IdTenant, t.TimeZoneId, DATENAME(weekday, l.LocalCreatedAt), DATEPART(hour, l.LocalCreatedAt)
ORDER BY m.IdTenant, members_registered DESC;
