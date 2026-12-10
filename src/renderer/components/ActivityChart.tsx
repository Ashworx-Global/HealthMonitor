import { Area, AreaChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { ChartPoint } from '../metrics'
export function ActivityChart({ data }: { data: ChartPoint[] }) {
  return <div className="chart" role="img" aria-label="Distance by day in kilometers"><ResponsiveContainer width="100%" height={230}>
    <AreaChart data={data} margin={{ top: 10, right: 15, left: -22, bottom: 0 }}>
      <defs><linearGradient id="rideFill" x1="0" x2="0" y1="0" y2="1"><stop offset="0%" stopColor="var(--hm-vital)" stopOpacity={0.35}/><stop offset="100%" stopColor="var(--hm-vital)" stopOpacity={0}/></linearGradient></defs>
      <CartesianGrid stroke="var(--hm-line)" strokeDasharray="3 5" vertical={false}/><XAxis dataKey="day" tickFormatter={s => s.slice(5)} stroke="var(--hm-subtle)" tickLine={false}/><YAxis stroke="var(--hm-subtle)" tickLine={false}/><Tooltip contentStyle={{ background: 'var(--hm-surface)', border: '1px solid var(--hm-line-strong)', color: 'var(--hm-text)' }} formatter={value => [`${value} km`, 'Distance']}/>
      <Area type="monotone" dataKey="value" stroke="var(--hm-vital)" strokeWidth={3} fill="url(#rideFill)" connectNulls={false}/>
    </AreaChart>
  </ResponsiveContainer></div>
}
