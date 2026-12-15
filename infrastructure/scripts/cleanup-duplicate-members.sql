-- Spec 002, T13: one-time cleanup of people registered more than once between branches.
-- The rule is in docs/specs/002-branches-and-clear-home/spec.md ("Data cleanup").
--
-- Input: a temp table #People (Person int, IdMember int), one row per record; the same Person number
-- means the same human. Create it in a file that stays OUTSIDE the repository, and run it first, in the
-- same sqlcmd session (two -i files). Example of the input file:
--   CREATE TABLE #People (Person int NOT NULL, IdMember int NOT NULL);
--   INSERT INTO #People VALUES (1, 101), (1, 202), (2, 303), (2, 404);
--
-- Run (dry run first; -b stops at the first error):
--   sqlcmd <connection> -b -v Apply=0 -i input.sql -i cleanup-duplicate-members.sql
--   sqlcmd <connection> -b -v Apply=1 -i input.sql -i cleanup-duplicate-members.sql
--
-- Optional: a second temp table #SamePerson (Person int), with the Person numbers that the owner CONFIRMS are the same
-- human. For them, overlapping dates are not a doubt (the person paid in both records): they are gathered anyway.
--   CREATE TABLE #SamePerson (Person int NOT NULL);
--   INSERT INTO #SamePerson VALUES (5), (16);
--
-- Everything happens inside one transaction: Apply=0 rolls it back, Apply=1 commits it, any error rolls it back.
-- The output has IDs only: no names, phones or photos. Keep it: the "Moved" table is how a move is reverted.

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID('tempdb..#People') IS NULL
    THROW 50000, 'Load the input first: #People (Person, IdMember).', 1;
IF EXISTS (SELECT 1 FROM #People p LEFT JOIN Membership.Members m ON m.IdMember = p.IdMember WHERE m.IdMember IS NULL)
    THROW 50001, 'Some IdMember of #People does not exist in Membership.Members.', 1;
IF EXISTS (SELECT IdMember FROM #People GROUP BY IdMember HAVING COUNT(*) > 1)
    THROW 50002, 'An IdMember appears more than once in #People.', 1;
IF OBJECT_ID('tempdb..#SamePerson') IS NULL
    CREATE TABLE #SamePerson (Person int NOT NULL);
IF EXISTS (SELECT 1 FROM #SamePerson WHERE Person NOT IN (SELECT Person FROM #People))
    THROW 50006, 'A Person of #SamePerson is not in #People.', 1;

DECLARE @Now datetime2 = SYSUTCDATETIME();

BEGIN TRANSACTION;

-- What moves from one record to another, with where it was before.
DECLARE @Moved TABLE (Kind varchar(12), Id int, FromMember int, FromTenant int, ToMember int, ToTenant int);
DECLARE @Before TABLE (Name varchar(40), Total int);
INSERT INTO @Before
SELECT 'Members', COUNT(*) FROM Membership.Members UNION ALL
SELECT 'Subscriptions', COUNT(*) FROM Membership.Subscriptions UNION ALL
SELECT 'SubscriptionMembers', COUNT(*) FROM Membership.SubscriptionMembers UNION ALL
SELECT 'MemberTransactions', COUNT(*) FROM Billing.MemberTransactions UNION ALL
SELECT 'MemberTransactionDetails', COUNT(*) FROM Billing.MemberTransactionDetails;

-- One row per record, with its last purchase (an owned membership that was not cancelled).
SELECT p.Person, m.IdMember, m.IdTenant, m.IsDeleted,
       lp.CreatedAt AS LastPurchaseAt, lp.IdSubscription AS LastPurchaseId,
       CAST(NULL AS varchar(12)) AS Role, CAST(NULL AS varchar(60)) AS Reason
INTO #Records
FROM #People p
JOIN Membership.Members m ON m.IdMember = p.IdMember
OUTER APPLY (SELECT TOP 1 s.CreatedAt, s.IdSubscription
             FROM Membership.Subscriptions s
             WHERE s.IdMemberOwner = m.IdMember AND s.CancelledAt IS NULL
             ORDER BY s.CreatedAt DESC, s.IdSubscription DESC) lp;

-- Rule 1: the record with the most recent purchase stays.
WITH ranked AS (
    SELECT Role, ROW_NUMBER() OVER (PARTITION BY Person ORDER BY LastPurchaseAt DESC, LastPurchaseId DESC) AS rn
    FROM #Records
    WHERE LastPurchaseAt IS NOT NULL)
UPDATE ranked SET Role = 'KEEP' WHERE rn = 1;

-- Nobody can be chosen: leave the whole person out.
UPDATE #Records SET Role = 'SKIP', Reason = 'no purchases'
WHERE Person NOT IN (SELECT Person FROM #Records WHERE Role = 'KEEP');
UPDATE #Records SET Role = 'SKIP', Reason = 'the record to keep is deleted'
WHERE Person IN (SELECT Person FROM #Records WHERE Role = 'KEEP' AND IsDeleted = 1);

UPDATE #Records SET Role = IIF(IsDeleted = 1, 'ALREADY', 'DELETE') WHERE Role IS NULL;

-- Safety 1: a record to delete with a current membership (owner or companion) stops everything.
SELECT DISTINCT r.IdMember AS StopIdMember
FROM #Records r
JOIN Membership.SubscriptionMembers sm ON sm.IdMember = r.IdMember
JOIN Membership.Subscriptions s ON s.IdSubscription = sm.IdSubscription
WHERE r.Role = 'DELETE' AND s.CancelledAt IS NULL AND s.EndDate >= @Now;
IF @@ROWCOUNT > 0
    THROW 50003, 'Stopped: a record to delete has a current membership (IDs above). Take that person out of the input.', 1;

-- Safety 2: a group membership (the record is a companion, or has companions) would be cut in two by a move: leave it out.
UPDATE r SET Role = 'SKIP', Reason = 'group membership'
FROM #Records r
WHERE r.Role = 'DELETE' AND EXISTS (
    SELECT 1
    FROM Membership.SubscriptionMembers sm
    JOIN Membership.Subscriptions s ON s.IdSubscription = sm.IdSubscription
    WHERE (sm.IdMember = r.IdMember AND s.IdMemberOwner <> r.IdMember)
       OR (s.IdMemberOwner = r.IdMember AND sm.IdMember <> r.IdMember));

-- Safety 3: memberships that overlap with the ones of the record that stays may be another person: leave it out,
-- unless the owner confirmed the person in #SamePerson. A cancelled membership does not count: it explains a correction.
UPDATE r SET
    Role   = IIF(r.Person IN (SELECT Person FROM #SamePerson), r.Role, 'SKIP'),
    Reason = IIF(r.Person IN (SELECT Person FROM #SamePerson), 'overlaps, confirmed same person', 'overlaps with the record to keep')
FROM #Records r
WHERE r.Role = 'DELETE' AND EXISTS (
    SELECT 1
    FROM #Records k
    JOIN Membership.SubscriptionMembers kb ON kb.IdMember = k.IdMember
    JOIN Membership.Subscriptions ks ON ks.IdSubscription = kb.IdSubscription AND ks.CancelledAt IS NULL
    JOIN Membership.SubscriptionMembers rb ON rb.IdMember = r.IdMember
    JOIN Membership.Subscriptions rs ON rs.IdSubscription = rb.IdSubscription AND rs.CancelledAt IS NULL
    WHERE k.Person = r.Person AND k.Role = 'KEEP'
      AND rs.IdSubscription <> ks.IdSubscription
      AND rs.StartDate < ks.EndDate AND ks.StartDate < rs.EndDate);

SELECT Person, IdMember, IdTenant, Role, Reason FROM #Records ORDER BY Person, Role, IdMember;

-- Rule 2: the record that stays takes the photo and the phone it lacks from the records that go.
UPDATE m SET
    PhotoUrl = CASE WHEN NULLIF(m.PhotoUrl, N'') IS NULL AND ph.PhotoUrl IS NOT NULL THEN ph.PhotoUrl ELSE m.PhotoUrl END,
    Phone    = CASE WHEN NULLIF(m.Phone, N'')    IS NULL AND pn.Phone    IS NOT NULL THEN pn.Phone    ELSE m.Phone    END,
    UpdatedAt = @Now
OUTPUT inserted.IdMember AS CopiedToIdMember,
       CAST(IIF(NULLIF(deleted.PhotoUrl, N'') IS NULL AND inserted.PhotoUrl IS NOT NULL, 1, 0) AS bit) AS Photo,
       CAST(IIF(NULLIF(deleted.Phone, N'')    IS NULL AND inserted.Phone    IS NOT NULL, 1, 0) AS bit) AS Phone
FROM Membership.Members m
JOIN #Records k ON k.IdMember = m.IdMember AND k.Role = 'KEEP'
OUTER APPLY (SELECT TOP 1 x.PhotoUrl FROM #Records d JOIN Membership.Members x ON x.IdMember = d.IdMember
             WHERE d.Person = k.Person AND d.Role = 'DELETE' AND NULLIF(x.PhotoUrl, N'') IS NOT NULL
             ORDER BY d.LastPurchaseAt DESC) ph
OUTER APPLY (SELECT TOP 1 x.Phone FROM #Records d JOIN Membership.Members x ON x.IdMember = d.IdMember
             WHERE d.Person = k.Person AND d.Role = 'DELETE' AND NULLIF(x.Phone, N'') IS NOT NULL
             ORDER BY d.LastPurchaseAt DESC) pn
WHERE (NULLIF(m.PhotoUrl, N'') IS NULL AND ph.PhotoUrl IS NOT NULL)
   OR (NULLIF(m.Phone, N'')    IS NULL AND pn.Phone    IS NOT NULL);

-- Rule 3 (history): the memberships, add-ons, payments and their lines of the records that go pass to the record that
-- stays, with its branch. The branch filter hides anything that is not in the branch of its member, so owner and branch
-- must move together. Membership and payment IDs do not change.
SELECT s.IdSubscription, k.IdMember AS ToMember, k.IdTenant AS ToTenant
INTO #MovingSubscriptions
FROM #Records r
JOIN #Records k ON k.Person = r.Person AND k.Role = 'KEEP'
JOIN Membership.Subscriptions s ON s.IdMemberOwner = r.IdMember
WHERE r.Role = 'DELETE';

SELECT t.IdMemberTransaction, k.IdMember AS ToMember, k.IdTenant AS ToTenant
INTO #MovingPayments
FROM #Records r
JOIN #Records k ON k.Person = r.Person AND k.Role = 'KEEP'
JOIN Billing.MemberTransactions t ON t.IdMember = r.IdMember
WHERE r.Role = 'DELETE';

UPDATE s SET IdMemberOwner = mv.ToMember, IdTenant = mv.ToTenant
OUTPUT 'Subscription', inserted.IdSubscription, deleted.IdMemberOwner, deleted.IdTenant, inserted.IdMemberOwner, inserted.IdTenant INTO @Moved
FROM Membership.Subscriptions s
JOIN #MovingSubscriptions mv ON mv.IdSubscription = s.IdSubscription;

UPDATE sm SET IdMember = mv.ToMember, IdTenant = mv.ToTenant
FROM Membership.SubscriptionMembers sm
JOIN #MovingSubscriptions mv ON mv.IdSubscription = sm.IdSubscription;

UPDATE ao SET IdTenant = mv.ToTenant
FROM Membership.SubscriptionAddOns ao
JOIN #MovingSubscriptions mv ON mv.IdSubscription = ao.IdSubscription;

UPDATE t SET IdMember = mv.ToMember, IdTenant = mv.ToTenant
OUTPUT 'Payment', inserted.IdMemberTransaction, deleted.IdMember, deleted.IdTenant, inserted.IdMember, inserted.IdTenant INTO @Moved
FROM Billing.MemberTransactions t
JOIN #MovingPayments mv ON mv.IdMemberTransaction = t.IdMemberTransaction;

UPDATE d SET IdTenant = mv.ToTenant
FROM Billing.MemberTransactionDetails d
JOIN #MovingPayments mv ON mv.IdMemberTransaction = d.IdMemberTransaction;

SELECT Kind, Id, FromMember, FromTenant, ToMember, ToTenant FROM @Moved ORDER BY Kind, Id;

-- Nothing may stay behind in a record that goes.
IF EXISTS (SELECT 1 FROM Membership.Subscriptions s JOIN #Records r ON r.IdMember = s.IdMemberOwner AND r.Role = 'DELETE')
   OR EXISTS (SELECT 1 FROM Membership.SubscriptionMembers sm JOIN #Records r ON r.IdMember = sm.IdMember AND r.Role = 'DELETE')
   OR EXISTS (SELECT 1 FROM Billing.MemberTransactions t JOIN #Records r ON r.IdMember = t.IdMember AND r.Role = 'DELETE')
    THROW 50005, 'Stopped: a record to delete still has memberships or payments. Nothing was saved.', 1;

-- Rule 3 (state): the records that go are marked as deleted, like the "Eliminar" button does. "Restaurar" brings them back, empty.
UPDATE m SET IsDeleted = 1
OUTPUT inserted.IdMember AS DeletedIdMember
FROM Membership.Members m
JOIN #Records r ON r.IdMember = m.IdMember AND r.Role = 'DELETE';

-- Nothing is created or removed, only moved: the counts must be the same as before.
DECLARE @After TABLE (Name varchar(40), Total int);
INSERT INTO @After
SELECT 'Members', COUNT(*) FROM Membership.Members UNION ALL
SELECT 'Subscriptions', COUNT(*) FROM Membership.Subscriptions UNION ALL
SELECT 'SubscriptionMembers', COUNT(*) FROM Membership.SubscriptionMembers UNION ALL
SELECT 'MemberTransactions', COUNT(*) FROM Billing.MemberTransactions UNION ALL
SELECT 'MemberTransactionDetails', COUNT(*) FROM Billing.MemberTransactionDetails;

SELECT b.Name, b.Total AS Before, a.Total AS After FROM @Before b JOIN @After a ON a.Name = b.Name;
IF EXISTS (SELECT 1 FROM @Before b JOIN @After a ON a.Name = b.Name WHERE a.Total <> b.Total)
    THROW 50004, 'Stopped: a count changed. Nothing was saved.', 1;

IF $(Apply) = 1
BEGIN
    COMMIT TRANSACTION;
    SELECT 'APPLIED' AS Result;
END
ELSE
BEGIN
    ROLLBACK TRANSACTION;
    SELECT 'DRY RUN: nothing changed' AS Result;
END
