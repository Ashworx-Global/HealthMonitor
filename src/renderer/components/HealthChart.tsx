import { Line, LineChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { ChartPoint } from '../metrics'
export function HealthChart({ data, label }: { data: ChartPoint[]; label: string }) {
  return <div className="chart" role="img" aria-label={`${label} by day, gaps represent unavailable data`}><ResponsiveContainer width="100%" height={180}>
    <LineChart data={data} margin={{ top: 10, right: 15, left: -22, bottom: 0 }}><CartesianGrid stroke="var(--hm-line)" strokeDasharray="3 5" vertical={false}/><XAxis dataKey="day" tickFormatter={s => s.slice(5)} stroke="var(--hm-subtle)" tickLine={false}/><YAxis stroke="var(--hm-subtle)" tickLine={false}/><Tooltip contentStyle={{ background: 'var(--hm-surface)', border: '1px solid var(--hm-line-strong)', color: 'var(--hm-text)' }}/><Line type="monotone" dataKey="value" stroke="var(--hm-borderline)" strokeWidth={3} dot={{ r: 3 }} connectNulls={false}/></LineChart>
  </ResponsiveContainer></div>
}
