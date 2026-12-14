# PaySplit Web

React 19 + Vite 6 + TypeScript front end for the PaySplit API.

- **Data:** TanStack Query (caching, retries, background refresh)
- **Routing:** React Router 7
- **Styling:** Tailwind CSS 4, with design tokens from the Figma in `src/index.css`
- **Charts:** Recharts. **Icons:** Lucide

## Run it

1. Start the API first (`dotnet run` in `src/PaySplit.Api`, on http://localhost:5080).
2. Then:

```bash
npm install
npm run dev
```

Open http://localhost:5173.

In development, Vite forwards every `/api/...` call to the API (see `vite.config.ts`). The browser sees one origin, so there are no CORS problems and the refresh-token cookie just works.

## Build for production

```bash
cp .env.example .env        # set VITE_API_URL=https://your-api.example.com
npm run build               # type-checks, then builds to dist/
```

Host `dist/` on any static host (Netlify, Vercel, Cloudflare Pages). Send every route to `index.html`, since this is a single-page app. On the API, add the site's URL to `App:AllowedOrigins` and set `App:FrontendUrl`.

## How it fits together

```
src/
  api/
    client.ts     fetch wrapper: bearer token in memory, refresh cookie, one shared refresh on 401, typed ApiError
    types.ts      TypeScript copies of the API's request/response shapes (money is kobo)
    hooks.ts      one React Query hook per endpoint, plus cache refresh after each change
  auth/           AuthProvider (restores the session on reload), route guards
  components/
    ui/           Button, Input, MoneyInput, Select, Modal, Badge, tables, empty/loading/error states, toasts
    layout/       top navigation, notifications bell, user menu, sign-in layout
    dashboard/    cash-flow chart and salary-partition donut
    rules/        Create/Edit Split Rule modal
    destinations/ wallet and beneficiary forms
    transactions/ shared activity table and receipt modal
    SelfieCapture.tsx   camera selfie for KYC, with photo upload as a fallback
  pages/          Landing, Dashboard, Split Rules, Destinations, Transactions, Analytics, Settings, KYC, auth pages
  lib/format.ts   naira/kobo conversion without float errors, Lagos dates, colours
```

## Sign-up flow (matches the Figma modals)

All of these open as modals over the blurred landing page:

1. **Create an account** (`/register`)
2. **Please check your email** (`/confirm-email`): type or paste the 6-digit code
3. **Welcome to PaySplit**: choose Go to Dashboard or Continue to KYC

**Welcome back!** (`/login`) has "Remember for 30 days" and Forgot password. **Complete KYC** (`/verify`) has three steps: Profile Basics, Identity Verification and Biometrics Liveness, then **Identity Approved**.

## Money rules in the UI

- The API speaks **kobo**. `naira(kobo)` formats for display (₦850,000 or ₦1,500.50).
- `<MoneyInput>` lets people type naira ("50,000") and hands back kobo, parsed as text so there are no floating-point errors.
- Percentages are sent as basis points: 10% is `1000`.
- Actions that move money (split my balance, withdraw) send an `Idempotency-Key`, so a double-click can't run them twice.

## Accessibility

- Keyboard-friendly dialogs: focus moves in, Escape closes, focus returns.
- A "skip to content" link.
- Labelled form fields, with errors announced to screen readers.
- Charts have text alternatives.
- Colour is never the only signal: badges carry text too.
- Reduced motion is respected.

## Admin area

Sign in at `/admin/login` with an account that has the Admin role. Create the first admin by setting `Admin:Email` and `Admin:Password` in the API's user-secrets.

- **Overview:** user and money totals, health alerts, platform cash flow, recent activity.
- **Manage Users:** search and filters; user detail with KYC, balances, wallets, beneficiaries, rules, splits and transactions; freeze or unfreeze.
- **Transfers:** anything not yet successful; recheck with Monnify; resolve transfers under review.
- **System Health:** ledger audit, and the webhook log with retry.
- **Audit Log:** every admin action.

Admins can't move money directly. Freezing and resolving are the only actions, and each one is logged.

