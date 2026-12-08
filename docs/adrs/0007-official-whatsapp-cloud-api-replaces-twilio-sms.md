# 7. Official WhatsApp Cloud API replaces Twilio SMS

## Status

Accepted (2026-12-08). Supersedes [ADR 0004](0004-replace-unofficial-whatsapp-with-twilio-sms.md).

## Context

The daily report tells each gym owner, at 08:30 their time, how many memberships expire today. Since ADR 0004 it went by Twilio SMS, because the unofficial WhatsApp API got our numbers blocked and the official API looked too slow to get.

- Gym owners read WhatsApp, not SMS. An SMS can only say "go to the app".
- The official WhatsApp Business Platform turned out to be quick to start: a Meta business portfolio, an app, a system user and one approved template. Business verification is not needed for a few messages to a few owners.
- The owners almost never save the members' phone numbers, so a flow where the owner writes to each member from the report would not work.

## Decision

- Send the report with the **WhatsApp Cloud API** (Meta, no intermediary) and the `UTILITY` template [`alerta_vencimientos_cuenta`](../../infrastructure/whatsapp/templates/alerta_vencimientos_cuenta.json): owner name, gym, how many expire, and the member names (comma separated, at most 10 plus "y N más").
- [`WhatsAppService`](../../src/shared/Acxess.Infrastructure/Services/WhatsAppService.cs) calls the Graph API with `HttpClient`. No SDK.
- `ISendRemindersService` sends an `ExpirationReport` instead of free text: templates need parameters, and the handler should not know the channel.
- **Replace** Twilio, with no switch between channels. Twilio code, package and settings are removed.
- The template is a file in the repository, created with the API. Templates belong to one WhatsApp account, so it must be created again in each account (test account, real account).
- The access token is a **system user** token that does not expire. It lives in the production Vault (`vault_whatsapp_access_token`), like every secret ([ADR 0006](0006-ansible-vault-is-the-only-source-of-secrets.md)). The system user needs two assets: the WhatsApp account **and** its messaging account, or Meta answers error `#10`.

## Consequences

- No webhook. The API answer means "accepted by Meta", not "delivered". If an owner stops getting the report (no WhatsApp on that number, blocked business), the app does not know. Mitigation: watch WhatsApp Manager the first weeks; a small webhook that only logs failed deliveries if needed.
- The test number can only send to about 5 numbers added by hand. Production needs a real phone number in the WhatsApp account, the template created again there and a new token. Until then, **do not release** this change: the owners would stop getting reports.
- Meta can move the template to `MARKETING` (more expensive) if the text sounds like promotion. The text only informs.
- Meta answers Mexican numbers with `wa_id` `521...` even if we send to `52...`. It matters only if we compare numbers from a webhook.
- One less paid provider (Twilio) and one less NuGet package.
