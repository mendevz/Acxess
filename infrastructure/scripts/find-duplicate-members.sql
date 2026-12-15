-- Spec 002, T14: lists the members that look registered more than once. Read only.
-- Same first word of the first name and same first surname, ignoring case and accents (like the warning of the new
-- member form, but simpler: it does not find a surname typed in the first-name field. Check the list by eye).
-- The output has names: only the owner runs it (login acxess_readonly), and does not paste it into Claude.
-- Person is a number to tell the groups apart. Use it in the input of cleanup-duplicate-members.sql.
WITH k AS (
    SELECT m.IdMember, m.IdTenant, m.FirstName, m.LastName,
           LEFT(LTRIM(m.FirstName), CHARINDEX(' ', LTRIM(m.FirstName) + ' ') - 1) COLLATE Latin1_General_CI_AI AS F,
           LEFT(LTRIM(m.LastName), CHARINDEX(' ', LTRIM(m.LastName) + ' ') - 1) COLLATE Latin1_General_CI_AI AS S
    FROM Membership.Members m
    WHERE m.IsDeleted = 0)
SELECT DENSE_RANK() OVER (ORDER BY k.F, k.S) AS Person, k.IdMember, k.IdTenant, k.FirstName, k.LastName,
       (SELECT MAX(s.CreatedAt) FROM Membership.Subscriptions s
         WHERE s.IdMemberOwner = k.IdMember AND s.CancelledAt IS NULL) AS LastPurchase,
       (SELECT COUNT(*) FROM Membership.Subscriptions s WHERE s.IdMemberOwner = k.IdMember) AS Memberships
FROM k
WHERE EXISTS (SELECT 1 FROM k AS other WHERE other.F = k.F AND other.S = k.S AND other.IdMember <> k.IdMember)
ORDER BY Person, k.IdMember;
