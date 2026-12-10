import { Bar, BarChart, CartesianGrid, Legend, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { ChartPoint, HeartPoint, IntensityPoint } from '../metrics'

const grid = <CartesianGrid stroke="var(--hm-line)" strokeDasharray="3 5" vertical={false}/>
const xAxis = <XAxis dataKey="day" tickFormatter={(s: string) => s.slice(5)} stroke="var(--hm-subtle)" tickLine={false}/>
const yAxis = <YAxis stroke="var(--hm-subtle)" tickLine={false}/>
const tooltipStyle = { background: 'var(--hm-surface)', border: '1px solid var(--hm-line-strong)', color: 'var(--hm-text)' }
const margin = { top: 10, right: 15, left: -14, bottom: 0 }

export function StepsChart({ data }: { data: ChartPoint[] }) {
  return <div className="chart" role="img" aria-label="Steps by day, gaps represent unavailable data"><ResponsiveContainer width="100%" height={200}>
    <BarChart data={data} margin={margin}>{grid}{xAxis}{yAxis}<Tooltip contentStyle={tooltipStyle} cursor={{ fill: 'var(--hm-cursor)' }} formatter={value => [Number(value).toLocaleString('en-US'), 'Steps']}/>
      <Bar dataKey="value" fill="var(--hm-vital)" radius={[4, 4, 0, 0]}/></BarChart>
  </ResponsiveContainer></div>
}

export function HeartRateChart({ data }: { data: HeartPoint[] }) {
  return <div className="chart" role="img" aria-label="Average and resting heart rate by day, gaps represent unavailable data"><ResponsiveContainer width="100%" height={200}>
    <LineChart data={data} margin={margin}>{grid}{xAxis}<YAxis stroke="var(--hm-subtle)" tickLine={false} domain={['dataMin - 5', 'dataMax + 5']}/><Tooltip contentStyle={tooltipStyle} formatter={(value, name) => [`${value} bpm`, name]}/><Legend wrapperStyle={{ fontSize: 11, color: 'var(--hm-muted)' }}/>
      <Line name="Daily average" type="monotone" dataKey="average" stroke="var(--hm-out-of-range)" strokeWidth={3} dot={{ r: 3 }} connectNulls={false}/>
      <Line name="Resting" type="monotone" dataKey="resting" stroke="var(--hm-borderline)" strokeWidth={2} strokeDasharray="5 4" dot={{ r: 2 }} connectNulls={false}/></LineChart>
  </ResponsiveContainer></div>
}

export function IntensityChart({ data }: { data: IntensityPoint[] }) {
  return <div className="chart" role="img" aria-label="Intensity minutes by day, vigorous minutes counted double"><ResponsiveContainer width="100%" height={200}>
    <BarChart data={data} margin={margin}>{grid}{xAxis}{yAxis}<Tooltip contentStyle={tooltipStyle} cursor={{ fill: 'var(--hm-cursor)' }} formatter={(value, name) => [`${value} min`, name]}/><Legend wrapperStyle={{ fontSize: 11, color: 'var(--hm-muted)' }}/>
      <Bar name="Moderate" dataKey="moderate" stackId="i" fill="var(--hm-vital)"/>
      <Bar name="Vigorous ×2" dataKey="vigorous" stackId="i" fill="var(--hm-borderline)" radius={[4, 4, 0, 0]}/></BarChart>
  </ResponsiveContainer></div>
}
