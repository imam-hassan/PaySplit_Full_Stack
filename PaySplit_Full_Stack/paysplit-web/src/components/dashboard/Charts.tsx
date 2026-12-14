import { Bar, BarChart, CartesianGrid, Cell, Pie, PieChart, ReferenceLine, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
import type { CashFlowPoint } from "../../api/types";
import { naira } from "../../lib/format";

/**
 * "Salary Allocation & Split Cash Flow": money to wallets above the line, money to beneficiaries below it.
 */
export function CashFlowChart({ series, height = 280 }: { series: CashFlowPoint[]; height?: number }) {
  const data = series.map((p) => ({ period: p.period, wallets: p.toWallets / 100, beneficiaries: -(p.toBeneficiaries / 100) }));
  const hasData = series.some((p) => p.toWallets || p.toBeneficiaries);

  return (
    <figure>
      <div style={{ height }} aria-hidden={!hasData}>
        <ResponsiveContainer width="100%" height="100%">
          <BarChart data={data} stackOffset="sign" margin={{ top: 8, right: 8, bottom: 0, left: 0 }}>
            <defs>
              <linearGradient id="walletFill" x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor="#33a1f5" />
                <stop offset="100%" stopColor="#8ecdff" />
              </linearGradient>
            </defs>
            <CartesianGrid vertical={false} stroke="#eef0f4" />
            <XAxis dataKey="period" tickLine={false} axisLine={false} tick={{ fontSize: 12, fill: "#667085" }} />
            <YAxis tickLine={false} axisLine={false} width={56} tick={{ fontSize: 12, fill: "#667085" }}
              tickFormatter={(v: number) => naira(Math.abs(v) * 100, { compact: true })} />
            <ReferenceLine y={0} stroke="#98a2b3" strokeDasharray="4 4" />
            <Tooltip
              cursor={{ fill: "rgba(51,161,245,0.06)" }}
              formatter={(value, name) => [naira(Math.abs(Number(value)) * 100), name === "wallets" ? "Wallets" : "Beneficiaries"]}
              contentStyle={{ borderRadius: 12, border: "1px solid #e7eaf0", fontSize: 13 }}
            />
            <Bar dataKey="wallets" stackId="flow" fill="url(#walletFill)" radius={[8, 8, 0, 0]} maxBarSize={48} />
            <Bar dataKey="beneficiaries" stackId="flow" fill="#101828" radius={[0, 0, 8, 8]} maxBarSize={48} />
          </BarChart>
        </ResponsiveContainer>
      </div>
      <figcaption className="sr-only">
        {series.map((p) => `${p.period}: ${naira(p.toWallets)} to wallets, ${naira(p.toBeneficiaries)} to beneficiaries.`).join(" ")}
      </figcaption>
    </figure>
  );
}

/** "Salary Partition" donut: wallets, beneficiaries, and what's left, with the remaining amount in the middle. */
export function PartitionDonut({ income, toWallets, toBeneficiaries, remaining, remainingPercent }: {
  income: number; toWallets: number; toBeneficiaries: number; remaining: number; remainingPercent: number;
}) {
  const data = income > 0
    ? [
        { name: "Wallets", value: toWallets, color: "#33a1f5" },
        { name: "Beneficiaries", value: toBeneficiaries, color: "#101828" },
        { name: "Remaining", value: remaining, color: "#e4e7ec" },
      ]
    : [{ name: "Nothing yet", value: 1, color: "#e4e7ec" }];

  return (
    <div className="relative mx-auto aspect-square w-full max-w-[240px]">
      <ResponsiveContainer width="100%" height="100%">
        <PieChart>
          <Pie data={data} dataKey="value" innerRadius="72%" outerRadius="92%" startAngle={90} endAngle={-270}
            stroke="none" paddingAngle={income > 0 ? 2 : 0} cornerRadius={8} isAnimationActive={false}>
            {data.map((d) => <Cell key={d.name} fill={d.color} />)}
          </Pie>
        </PieChart>
      </ResponsiveContainer>
      <div className="absolute inset-0 flex flex-col items-center justify-center text-center">
        <p className="text-xs text-muted">Salary remaining</p>
        <p className="text-xl font-semibold tabular-nums">{naira(remaining)}</p>
        <p className="text-xs font-medium text-success-600">{income > 0 ? `${remainingPercent}% left` : "No salary yet this month"}</p>
      </div>
    </div>
  );
}
