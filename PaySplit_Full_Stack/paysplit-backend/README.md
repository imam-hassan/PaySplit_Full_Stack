# PaySplit API

ASP.NET Core (.NET 10) + EF Core + SQLite backend for PaySplit: salary lands in a dedicated collection account, and PaySplit splits it into savings and transfers by the user's rules, every pay cycle.

- **Auth:** ASP.NET Identity + JWT access tokens (15 min) + rotating refresh tokens in an httpOnly cookie
- **KYC:** Dojah sandbox: BVN or NIN + liveness check + selfie match
- **Payments:** Monnify sandbox: reserved (collection) accounts, pay-in webhooks, single transfers
- **Money:** whole kobo (`long`) everywhere, double-entry ledger, no floats

---

## 1. Run it locally

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
cd src/PaySplit.Api

# Option A: put your keys in src/PaySplit.Api/appsettings.Local.json (git-ignored, Development only).
# Option B: use user-secrets, as below. Never put keys in appsettings.json.
dotnet user-secrets set "Monnify:ApiKey"              "MK_TEST_..."
dotnet user-secrets set "Monnify:SecretKey"           "..."
dotnet user-secrets set "Monnify:ContractCode"        "..."
dotnet user-secrets set "Monnify:WalletAccountNumber" "..."   # Monnify dashboard > Disbursements > wallet account number
dotnet user-secrets set "Dojah:AppId"                 "..."
dotnet user-secrets set "Dojah:SecretKey"             "test_sk_..."
dotnet user-secrets set "Admin:Email"                 "you@example.com"   # first admin (optional)
dotnet user-secrets set "Admin:Password"              "a-Strong-password-1"

dotnet run
```

- API: `http://localhost:5080`
- Interactive API docs (dev only): `http://localhost:5080/scalar`
- Health: `http://localhost:5080/health`

The app creates the SQLite database in `src/PaySplit.Api/data/` on first run. Development uses throwaway JWT and PII keys from `appsettings.Development.json`; production must set its own.

**Migrations (do this once before deploying):**

```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add InitialCreate
```

With migrations present, the app applies them at startup. Without them it creates the schema directly (fine for local testing).

**Tests:**

```bash
cd tests/PaySplit.Tests && dotnet test
```

They cover:
- the split maths, including 2,000 random cases checking that nothing is lost or created
- rounding
- rule conditions (minimum amount, sender match) and monthly targets
- the ledger's no-overdraft, duplicate and concurrency guards
- the one-split-per-pay-in constraint
- dates in Nigerian time

---

## 2. Sandbox setup

### Monnify
1. Create a sandbox account at app.monnify.com and copy the API key, secret key and contract code (Developer > API Keys & Contracts).
2. **Enable disbursements**: Settings > Preferences > "Enable Disbursements to third party accounts".
3. **Transfer OTP:** Monnify turns on 2FA for transfers by default, even in sandbox. Transfers then sit in `AwaitingAuthorization`. Ask Monnify support to disable MFA on your sandbox account so automatic splits can complete.
4. **Webhook URL** (Developer > Webhook URLs), for transactions and disbursements:
   `https://YOUR-API/api/webhooks/monnify`
   Locally, expose your API with a free tunnel: `cloudflared tunnel --url http://localhost:5080` (or ngrok).
5. **Simulate a salary:** send a transfer to the user's collection account number with the Monnify bank simulator (websim.sdk.monnify.com).
   No tunnel? Call `POST /api/collection-account/sync` ("Check for new payments") and the API pulls recent pay-ins from Monnify itself.

Monnify only signs webhooks in production. In sandbox the API accepts unsigned webhooks but **re-checks every event with Monnify's API** before moving money, so a fake webhook can't credit anyone. In production set `Monnify:RequireWebhookSignature=true` and optionally `Monnify:WebhookAllowedIps`.

### Dojah
Create a sandbox app at app.dojah.io and copy the App ID and sandbox secret key. Sandbox test values: **BVN `22222222222`**, **NIN `70123456789`**. Selfies must be real JPEG/PNG photos (2 KB to 5 MB).

### Email
- `Email:Mode=Log` (default): emails are printed in the console.
- `Email:Mode=Smtp`: any free SMTP works, e.g. a Mailtrap sandbox inbox or Brevo's free plan. Set `Email:SmtpHost/SmtpPort/SmtpUser/SmtpPassword/FromEmail`.

---

## 3. How the money stays correct

| Requirement | How it's done |
|---|---|
| Amounts always add up | All money is `long` kobo. Every ledger posting must sum to zero or it's refused. `SplitCalculator` guarantees `allocated + leftover == available` (property-tested). |
| Rounding | Percentages round **down** to the kobo (`Int128` maths, no overflow). The leftover kobo stays in the user's collection account and is shown as leftover. |
| Auditable record | Double-entry ledger: `LedgerTransaction` + `LedgerEntry` with `BalanceAfter` on every line. Cached balances can be rebuilt from entries (`LedgerService.AuditAsync`). Splits keep a snapshot of each rule, so history never changes when rules change. |
| No overdraft / lost updates | User accounts can't go below zero. Every balance change bumps a concurrency token, so two writers can't both spend the same money. |
| Never double-run a pay cycle | Each pay-in is split by a run with key `payin:{id}`, and `SplitRun` has a **unique index on (UserId, RunKey)** (plus unique `PayInId`). Webhook, scheduler and "Run now" all go through the same path, so only one can win. Manual "split my balance" runs need an `Idempotency-Key`, so a double-click can't run twice. |
| Never pay a beneficiary twice | Each transfer has a fixed reference. Unknown outcomes (timeouts, 5xx) are never re-sent blindly: we ask Monnify for that reference's status first. A new reference is only used after Monnify confirms the last one **failed**. Ledger references are unique, so settling or refunding twice is impossible. |
| Failures and delays | Failed transfers retry with backoff (3 attempts), then the money is refunded to the collection account and the user is told. Stuck "unknown" transfers are flagged `NeedsReview` after 2 hours and the money stays reserved. Reversals put money back. |
| Webhooks | Stored first (unique event key, so resends are ignored), answered with 200 straight away, processed in the background, retried if processing fails, and always re-verified with Monnify. |
| Funding | Splits are funded only from the collection account balance. Nothing ever debits the user's external bank. |

**Money flow in the ledger:**

```
Pay-in:          External inflow  -> Collection
Savings rule:    Collection       -> Savings wallet
Transfer rule:   Collection       -> In transit       (reserved)
  succeeded:     In transit       -> External payouts
  failed:        In transit       -> Collection       (refund)
  reversed:      External payouts -> Collection
Withdraw saving: Savings wallet   -> Collection
```

**How splitting works (matches the Figma rule modal):**

Each rule has:
- **Destination:** a wallet ("Move to Wallet") or a beneficiary ("Send to Beneficiary").
- **Allocation:** a fixed amount, or a percentage of the inflow.
- **Qualifying-inflow condition:**
  - `EveryInflow`
  - `MinimumAmount` (only inflows of at least X)
  - `FromSender` (only money whose sender account name matches, e.g. your employer). The match ignores case, punctuation and word order.
- **Execution mode:**
  - `AsMoneyComesIn`: applies on every qualifying inflow.
  - `MonthlyTarget`: keeps applying until the month's target is reached, then stops until next month. Failed transfers don't count toward the target.
- **Priority** (order) and **Active/Paused**.

**When splits run** (Split settings):
- `OnPayIn` (default): every pay-in is split the moment it lands. That pay-in is the pay cycle.
- `OnPayDay`: pay-ins wait in the collection account and are split on the user's pay day (1-28).
- `AutoRun = false`: pay-ins wait until the user presses "Run split".
- A scheduler checks every minute and picks up any pay-in that should have been split but wasn't.
- `POST /api/splits/run` splits waiting pay-ins now, or, with `mode: "AvailableBalance"`, splits money already sitting in the account.

**Not enough money:** `PayInPriorityOrder` (default) pays rules in order and skips any that no longer fit. `SkipCycle` moves nothing and tells the user.

---

## 4. Security

- Fallback policy: every endpoint needs a valid JWT unless it's marked public (auth, webhook, health).
- Every query is scoped to the signed-in user's id from the token. Ids from the client are never trusted for ownership.
- Passwords: Identity hashing, 8+ chars with upper, lower and digit, lockout after 5 failures for 15 minutes.
- Refresh tokens: random, stored as SHA-256 hashes, rotated on every use, reuse revokes the whole session family. Password change or reset revokes everything, and the security stamp check kills old access tokens.
- Rate limits on auth, KYC, lookups and money actions.
- KYC is enforced server-side: unverified users can create rules, beneficiaries and savings, but no money is sent for them.
- BVN/NIN: only the last 4 digits and a keyed HMAC (to block one ID on two accounts) are stored. The raw number is encrypted with ASP.NET Data Protection just long enough to open the Monnify account, then wiped. Selfies are never stored.
- Beneficiary names always come from Monnify's name enquiry, never from the client.
- Inputs are validated (DataAnnotations + service checks). Errors are RFC 7807 problem details with a stable `code`, and stack traces are never shown.
- CSV statements neutralise spreadsheet formula injection. Security headers are set and `Cache-Control: no-store` is used on all responses.

---

## 5. API for the React app

**All amounts are in kobo.** Show `amount / 100` with `toLocaleString('en-NG', { style: 'currency', currency: 'NGN' })`.

Auth pattern:
- Keep the `accessToken` in memory (not localStorage) and send it as `Authorization: Bearer ...`.
- Call the API with `credentials: 'include'` so the refresh cookie works.
- On a 401, call `POST /api/auth/refresh` once, then retry. If that fails too, send the user to login.
- On app load, call `/api/auth/refresh` to restore the session.

Errors look like: `{ status, title, code, traceId }`. Show `title` to the user and branch on `code`. Validation errors also have `errors: { field: [messages] }`.

| Method | Path | Purpose |
|---|---|---|
| POST | `/api/auth/register` | `{email,password,firstName,lastName,phoneNumber?,acceptedTerms:true}` → `{accessToken, accessTokenExpiresAt, user}` (`user.roles` contains `"Admin"` for admins) |
| POST | `/api/auth/login` | `{email,password,rememberMe}` → same. `rememberMe` keeps you signed in for 30 days |
| POST | `/api/auth/admin/login` | same, but only for admins (403 `not_admin`) |
| POST | `/api/auth/refresh` | uses cookie → same |
| POST | `/api/auth/logout` | revokes the refresh cookie |
| POST | `/api/auth/confirm-email` | `{email, code}`, the 6-digit code from the email (when not signed in) |
| POST | `/api/auth/resend-confirmation` | `{email}`, sends a new code |
| POST | `/api/me/verify-email` | `{code}`, confirms the signed-in user's email |
| POST | `/api/me/resend-verification` | sends a new code to the signed-in user |
| POST | `/api/auth/forgot-password` | `{email}` |
| POST | `/api/auth/reset-password` | `{email, token, newPassword}` |
| GET/PUT | `/api/me` | profile |
| POST | `/api/me/change-password` | `{currentPassword,newPassword}`, then sign in again |
| GET | `/api/dashboard` | everything on the dashboard: salary account balance, Split Allocation card, Total in Wallets card + wallets, Expected Next Split Run (date + fund status), Salary Partition donut, recent activity, latest notifications, setup checklist with % |
| GET | `/api/analytics?from=&to=&groupBy=day\|week\|month` | cash-flow series (inflow / wallets / beneficiaries), totals, change vs previous period, breakdown by destination and category. Powers the dashboard chart and the Analytics page |
| GET | `/api/kyc` | status, masked ID, last failure reason, attempts left today |
| POST | `/api/kyc/verify` | `{idType:"BVN"\|"NIN", idNumber, selfieImage}` (base64 or data URL) → `{status, reason, collectionAccount, collectionAccountError}` |
| GET/POST | `/api/collection-account` | get, or create/retry creation |
| POST | `/api/collection-account/sync` | "Check for new payments" |
| GET | `/api/banks` | bank list for pickers |
| GET | `/api/beneficiaries/resolve?accountNumber=&bankCode=` | name enquiry, shows the real account name before saving |
| GET/POST | `/api/beneficiaries` | list / `{nickname, accountNumber, bankCode}` |
| PUT/DELETE | `/api/beneficiaries/{id}` | rename / remove (also switches off its rules) |
| GET | `/api/savings/options` | wallet categories and accent colours for the Create Wallet form |
| GET/POST | `/api/savings` | list / `{name, category, accentColor, targetAmount?}` (no target = leave it out) |
| PUT/DELETE | `/api/savings/{id}` | edit / archive (must be empty) |
| POST | `/api/savings/{id}/withdraw` | `{amount}` + optional `Idempotency-Key` header → back to collection account |
| GET | `/api/split-rules?status=active\|paused&search=` | rules with `allocatedThisMonth` and `status` |
| GET | `/api/split-rules/overview` | Split Rules page header: salary baseline, total allocated, remainder, % and bar segments, plus all rules |
| POST | `/api/split-rules` | `{name, destinationType:"Savings"\|"Beneficiary", savingsWalletId?, beneficiaryId?, amountType:"Fixed"\|"Percentage", fixedAmount?, percentageBasisPoints? (10% = 1000), condition:"EveryInflow"\|"MinimumAmount"\|"FromSender", conditionMinAmount?, conditionSenderName?, executionMode:"AsMoneyComesIn"\|"MonthlyTarget", monthlyTargetAmount?, priority?, isActive}` |
| GET/PUT/DELETE | `/api/split-rules/{id}` | get / edit / delete |
| POST | `/api/split-rules/{id}/pause`, `/resume` | pause / resume |
| PUT | `/api/split-rules/order` | `{ruleIds:[...]}` in run order (drag-and-drop) |
| GET | `/api/split-rules/preview?income=&sender=` | live preview: each line, leftover, rules that don't apply or were skipped |
| GET/PUT | `/api/split-settings` | `{autoRun, triggerMode:"OnPayIn"\|"OnPayDay", payDay, insufficientFundsPolicy, expectedIncome?}` |
| GET | `/api/splits?page=&status=` | past splits |
| GET | `/api/splits/upcoming` | next pay date, fund status, pay-ins waiting, planned split |
| GET | `/api/splits/{id}` | one split with every allocation and its transfer status |
| POST | `/api/splits/run` | `{mode:"PendingInflows"}` (default) or `{mode:"AvailableBalance", amount?}` + `Idempotency-Key` header |
| GET | `/api/transactions?page=&direction=in\|out\|savings&category=wallets\|beneficiaries\|salary\|refunds&search=&from=&to=&savingsWalletId=&beneficiaryId=` | history (readable `reference` like `PS-20261210-7KQ2M9`, `category`, `status`) |
| GET | `/api/transactions/export?...same filters` | CSV export (the Export button) |
| GET | `/api/transactions/{id}` | detail with ledger entries |
| GET | `/api/transactions/{id}/receipt` | PDF receipt |
| GET | `/api/statements?from=2026-12-01&to=2026-12-31&format=pdf\|csv\|json` | statement |
| GET | `/api/notifications?unreadOnly=` | in-app notifications |
| GET | `/api/notifications/unread-count` | badge count |
| POST | `/api/notifications/{id}/read`, `/api/notifications/read-all` | mark read |

Enums are sent as strings. Dates are UTC ISO-8601. Show them in `Africa/Lagos`.

### Admin API (role `Admin`)

Create the first admin by setting `Admin:Email` and `Admin:Password` as secrets and starting the app once. Admins sign in with `POST /api/auth/admin/login`. Admins can look and can freeze accounts or close stuck transfers, but **can never move money directly**. Every admin action goes in the audit log.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/admin/overview?months=6` | user counts, money totals, transfer health, webhook backlog, ledger health, monthly series, recent activity |
| GET | `/api/admin/users?search=&kyc=&frozen=&page=` | Manage Users table |
| GET | `/api/admin/users/{id}` | user detail: KYC, account, balances, wallets, beneficiaries, rules, splits, transactions |
| POST | `/api/admin/users/{id}/freeze` `{reason}` / `/unfreeze` | freeze signs them out everywhere and pauses splits |
| GET | `/api/admin/transfers?status=` | transfers not yet successful (or by status) |
| POST | `/api/admin/transfers/{id}/recheck` | ask Monnify for the status now |
| POST | `/api/admin/transfers/{id}/resolve` `{outcome:"Succeeded"\|"Failed", note}` | close a transfer under review. Monnify's own answer always wins; Failed refunds the user |
| GET | `/api/admin/ledger/audit` | proves every balance matches its entries and the ledger sums to zero |
| GET | `/api/admin/webhooks?unprocessedOnly=` / POST `/{id}/retry` | webhook log and retry |
| GET | `/api/admin/audit-log` | who did what |

---

## 6. Deploy (free)

The `Dockerfile` builds a small image listening on port 8080. SQLite needs a **persistent disk** mounted at `/app/data`, or the database and keys reset on every deploy. Choose a free host that gives you a volume.

Set these environment variables (double underscore = nesting):

```
ASPNETCORE_ENVIRONMENT=Production
App__FrontendUrl=https://your-frontend.app
App__AllowedOrigins__0=https://your-frontend.app
Jwt__SigningKey=<random 64+ chars>
Security__PiiHashKey=<random 64+ chars>
Monnify__ApiKey=... Monnify__SecretKey=... Monnify__ContractCode=... Monnify__WalletAccountNumber=...
Dojah__AppId=... Dojah__SecretKey=...
Email__Mode=Smtp  Email__SmtpHost=... Email__SmtpUser=... Email__SmtpPassword=... Email__FromEmail=...
```

Generate keys with `openssl rand -base64 48`. Run only **one instance** with SQLite. Moving to PostgreSQL later means swapping the EF provider and creating fresh migrations.

---

## 7. Project layout

```
src/PaySplit.Api
  Domain/          entities and enums (ledger, splits, transfers, KYC)
  Data/            AppDbContext, indexes and constraints
  Services/        LedgerService, SplitCalculator (pure), SplitService, TransferService,
                   KycService, WebhookService/PayInService, DocumentService, TokenService
  Integrations/    Monnify, Dojah and email clients
  Jobs/            background workers: transfers, pay-cycle scheduler, webhooks, email outbox
  Controllers/     HTTP endpoints
  Contracts/       request/response DTOs
tests/PaySplit.Tests
```
