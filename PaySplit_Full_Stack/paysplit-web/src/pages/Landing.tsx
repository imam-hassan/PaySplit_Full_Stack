import { Link } from "react-router-dom";
import { ArrowRight } from "lucide-react";
import { useAuth } from "../auth/AuthContext";
import { Logo } from "../components/layout/Logo";

/** Public landing page from the Figma: dark hero with the dashboard on a laptop. */
export function LandingPage() {
  const { user } = useAuth();

  return (
    <div className="min-h-screen bg-[#05070b] text-white">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-50 focus:rounded-lg focus:bg-white focus:px-4 focus:py-2 focus:text-ink">
        Skip to content
      </a>

      {/* ---------- Top bar ---------- */}
      <header className="relative z-20">
        <div className="mx-auto flex h-[88px] max-w-[1440px] items-center justify-between px-5 sm:px-12">
          <Link to="/" aria-label="PaySplit home"><Logo light /></Link>
          <nav aria-label="Main" className="hidden items-center gap-10 text-[15px] text-white/90 md:flex">
            <Link to="/" className="hover:text-white">About PaySplit</Link>
            <Link to="/" className="hover:text-white">Blog</Link>
            <Link to="/" className="hover:text-white">Contact</Link>
          </nav>
          <div className="flex items-center gap-2 sm:gap-4">
            {user ? (
              <Link to="/dashboard" className="inline-flex h-12 items-center gap-2 rounded-xl bg-brand-500 px-5 text-sm font-medium hover:bg-brand-600 sm:h-14">
                Go to dashboard <ArrowRight className="size-4" aria-hidden />
              </Link>
            ) : (
              <>
                <Link to="/login" className="inline-flex h-12 items-center gap-2 rounded-xl px-4 text-sm font-medium hover:bg-white/10 sm:h-14">
                  Login <ArrowRight className="size-4" aria-hidden />
                </Link>
                <Link to="/register" className="inline-flex h-12 items-center gap-2 rounded-xl bg-brand-500 px-5 text-sm font-medium hover:bg-brand-600 sm:h-14">
                  Get Started <ArrowRight className="size-4" aria-hidden />
                </Link>
              </>
            )}
          </div>
        </div>
      </header>

      <main id="main">
        {/* ---------- Hero ---------- */}
        <section className="relative overflow-hidden" aria-labelledby="hero-title">
          <div className="pointer-events-none absolute inset-0" aria-hidden>
            <div className="absolute -left-40 top-20 size-[700px] rounded-full bg-[radial-gradient(circle,rgba(23,106,187,0.35),transparent_65%)]" />
            <div className="absolute -bottom-40 right-[-10%] size-[720px] rounded-full bg-[radial-gradient(circle,rgba(51,161,245,0.18),transparent_65%)]" />
          </div>

          <div className="relative mx-auto grid max-w-[1440px] items-center gap-12 px-5 pb-20 pt-10 sm:px-12 lg:min-h-[calc(100vh-88px)] lg:grid-cols-[minmax(0,500px)_1fr] lg:pb-0 lg:pt-0">
            <div>
              <h1 id="hero-title" className="text-5xl font-normal leading-[1.02] tracking-tight sm:text-6xl lg:text-[68px]">
                We automate salary partitions that ignite financial clarity.
              </h1>
              <div className="mt-8 flex flex-wrap gap-3">
                <StoreBadge store="apple" />
                <StoreBadge store="google" />
              </div>
            </div>

            <LaptopMockup />
          </div>
        </section>
      </main>
    </div>
  );
}

function StoreBadge({ store }: { store: "apple" | "google" }) {
  return (
    <span className="inline-flex h-[58px] items-center gap-3 rounded-2xl border border-white/10 bg-white/[0.06] pl-5 pr-6" role="img"
      aria-label={store === "apple" ? "Download on the App Store (coming soon)" : "Download on Google Play (coming soon)"}>
      {store === "apple" ? (
        <svg viewBox="0 0 24 24" className="size-7 fill-white" aria-hidden>
          <path d="M16.37 12.6c-.02-2.33 1.9-3.45 1.99-3.5-1.08-1.59-2.77-1.8-3.37-1.83-1.43-.15-2.8.84-3.53.84-.73 0-1.85-.82-3.04-.8-1.56.02-3 .91-3.81 2.3-1.62 2.82-.41 6.99 1.17 9.27.77 1.12 1.69 2.38 2.9 2.33 1.17-.05 1.6-.75 3.01-.75 1.4 0 1.8.75 3.03.73 1.25-.02 2.04-1.14 2.81-2.26.88-1.3 1.25-2.55 1.27-2.62-.03-.01-2.43-.93-2.45-3.71ZM14.07 5.75c.64-.78 1.08-1.86.96-2.94-.93.04-2.05.62-2.71 1.4-.6.69-1.12 1.79-.98 2.85 1.03.08 2.09-.53 2.73-1.31Z" />
        </svg>
      ) : (
        <svg viewBox="0 0 24 24" className="size-6" aria-hidden>
          <path d="M3.6 2.3 13.5 12 3.6 21.7a1.5 1.5 0 0 1-.6-1.2V3.5c0-.5.2-.9.6-1.2Z" fill="#33a1f5" />
          <path d="m16.8 8.7-3.3 3.3 3.3 3.3 3.8-2.2c.8-.5.8-1.7 0-2.2l-3.8-2.2Z" fill="#fbbc04" />
          <path d="M3.6 2.3 13.5 12l3.3-3.3L5.3 2.1c-.6-.3-1.2-.2-1.7.2Z" fill="#34a853" />
          <path d="M13.5 12 3.6 21.7c.5.4 1.1.5 1.7.2l11.5-6.6-3.3-3.3Z" fill="#ea4335" />
        </svg>
      )}
      <span className="leading-tight">
        <span className="block text-[11px] text-white/70">{store === "apple" ? "Download on the" : "Download on the"}</span>
        <span className="block text-[17px] font-medium">{store === "apple" ? "App Store" : "Google play"}</span>
      </span>
    </span>
  );
}

/** The dashboard drawn inside a laptop, built in HTML so it stays sharp at any size. */
function LaptopMockup() {
  return (
    <div className="relative mx-auto w-full max-w-[820px] lg:mr-[-6%] lg:mt-24" aria-hidden>
      <div className="[perspective:2200px]">
        <div className="origin-bottom rounded-t-[22px] border border-white/15 bg-[#0d0f14] p-[10px] shadow-[0_40px_120px_-20px_rgba(51,161,245,0.35)] [transform:rotateX(6deg)_rotateY(-14deg)]">
          <div className="overflow-hidden rounded-[12px] bg-canvas text-ink">
            <div className="flex h-8 items-center justify-between border-b border-line bg-white px-3">
              <Logo className="scale-75 origin-left" />
              <div className="flex gap-3 text-[8px] text-gray-600"><b className="text-ink">Dashboard</b><span>Transactions</span><span>Destination</span><span>Split Rules</span></div>
              <span className="size-4 rounded-full bg-brand-100" />
            </div>
            <div className="bg-brand-900 px-4 py-4 text-white">
              <p className="text-[13px]">Good Afternoon, Paul!</p>
              <p className="text-[7px] text-white/70">Saturday, December 25th</p>
            </div>
            <div className="grid grid-cols-4 gap-2 p-3">
              <div className="p-1"><p className="text-[7px] text-gray-600">Salary Account Balance</p><p className="text-[15px] font-semibold">₦850,000</p></div>
              {[["Split Allocation", "₦612,500"], ["Total in Wallets", "₦1,610,000"], ["Next Split Run", "Nov 25"]].map(([a, b]) => (
                <div key={a} className="rounded-lg bg-white p-2 ring-1 ring-brand-100"><p className="text-[7px] text-gray-600">{a}</p><p className="text-[11px] font-semibold">{b}</p></div>
              ))}
            </div>
            <div className="grid grid-cols-[1fr_120px] gap-2 px-3 pb-3">
              <div className="rounded-lg bg-white p-2 ring-1 ring-line">
                <p className="text-[7px] text-gray-600">Salary Allocation &amp; Split Cash Flow</p>
                <div className="mt-2 flex h-20 items-center gap-2">
                  {[55, 30, 70, 45, 80, 35, 60, 50].map((h, i) => (
                    <div key={i} className="flex flex-1 flex-col items-center gap-0.5">
                      <div className="w-full rounded-t bg-gradient-to-b from-brand-500 to-brand-300" style={{ height: `${h * 0.45}px` }} />
                      <div className="w-full rounded-b bg-ink" style={{ height: `${(90 - h) * 0.25}px` }} />
                    </div>
                  ))}
                </div>
              </div>
              <div className="flex flex-col items-center justify-center rounded-lg bg-white p-2 ring-1 ring-line">
                <div className="relative size-16 rounded-full" style={{ background: "conic-gradient(#33a1f5 0 55%, #101828 55% 72%, #e4e7ec 72% 100%)" }}>
                  <div className="absolute inset-[6px] flex flex-col items-center justify-center rounded-full bg-white">
                    <span className="text-[5px] text-gray-500">Remaining</span>
                    <span className="text-[8px] font-semibold">₦237,500</span>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
        <div className="mx-[-6%] h-4 rounded-b-[18px] bg-gradient-to-b from-[#2a2d34] to-[#121318] shadow-[0_20px_40px_rgba(0,0,0,0.6)] [transform:rotateX(6deg)_rotateY(-14deg)]" />
      </div>
    </div>
  );
}
