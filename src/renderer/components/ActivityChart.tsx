import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { ChartPoint } from '../metrics'

/** Distance per week (each point's `day` is the Monday that starts the week). */
export function ActivityChart({ data }: { data: ChartPoint[] }) {
  return <div className="chart" role="img" aria-label="Distance per week in kilometers"><ResponsiveContainer width="100%" height={230}>
    <BarChart data={data} margin={{ top: 10, right: 15, left: -22, bottom: 0 }}>
      <CartesianGrid stroke="var(--hm-line)" strokeDasharray="3 5" vertical={false}/>
      <XAxis dataKey="day" tickFormatter={(s: string) => s.slice(2, 7)} minTickGap={28} stroke="var(--hm-subtle)" tickLine={false}/>
      <YAxis stroke="var(--hm-subtle)" tickLine={false} allowDecimals={false}/>
      <Tooltip contentStyle={{ background: 'var(--hm-surface)', border: '1px solid var(--hm-line-strong)', color: 'var(--hm-text)' }} cursor={{ fill: 'var(--hm-cursor)' }}
        labelFormatter={label => `Week of ${label}`} formatter={value => [`${value} km`, 'Distance']}/>
      <Bar dataKey="value" fill="var(--hm-vital)" radius={[4, 4, 0, 0]} minPointSize={3}/>
    </BarChart>
  </ResponsiveContainer></div>
}
