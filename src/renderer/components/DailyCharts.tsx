import { Bar, BarChart, CartesianGrid, Legend, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type { ChartPoint, HeartPoint, IntensityPoint } from '../metrics'

const grid = <CartesianGrid stroke="#283c3c" strokeDasharray="3 5" vertical={false}/>
const xAxis = <XAxis dataKey="day" tickFormatter={(s: string) => s.slice(5)} stroke="#748b87" tickLine={false}/>
const yAxis = <YAxis stroke="#748b87" tickLine={false}/>
const tooltipStyle = { background: '#182a29', border: '1px solid #38524c', color: '#f1ede3' }
const margin = { top: 10, right: 15, left: -14, bottom: 0 }

export function StepsChart({ data }: { data: ChartPoint[] }) {
  return <div className="chart" role="img" aria-label="Steps by day, gaps represent unavailable data"><ResponsiveContainer width="100%" height={200}>
    <BarChart data={data} margin={margin}>{grid}{xAxis}{yAxis}<Tooltip contentStyle={tooltipStyle} cursor={{ fill: '#ffffff0d' }} formatter={value => [Number(value).toLocaleString('en-US'), 'Steps']}/>
      <Bar dataKey="value" fill="#a8d7ad" radius={[4, 4, 0, 0]}/></BarChart>
  </ResponsiveContainer></div>
}

export function HeartRateChart({ data }: { data: HeartPoint[] }) {
  return <div className="chart" role="img" aria-label="Average and resting heart rate by day, gaps represent unavailable data"><ResponsiveContainer width="100%" height={200}>
    <LineChart data={data} margin={margin}>{grid}{xAxis}<YAxis stroke="#748b87" tickLine={false} domain={['dataMin - 5', 'dataMax + 5']}/><Tooltip contentStyle={tooltipStyle} formatter={(value, name) => [`${value} bpm`, name]}/><Legend wrapperStyle={{ fontSize: 11, color: '#9cafaa' }}/>
      <Line name="Daily average" type="monotone" dataKey="average" stroke="#e79a8c" strokeWidth={3} dot={{ r: 3 }} connectNulls={false}/>
      <Line name="Resting" type="monotone" dataKey="resting" stroke="#d8b78e" strokeWidth={2} strokeDasharray="5 4" dot={{ r: 2 }} connectNulls={false}/></LineChart>
  </ResponsiveContainer></div>
}

export function IntensityChart({ data }: { data: IntensityPoint[] }) {
  return <div className="chart" role="img" aria-label="Intensity minutes by day, vigorous minutes counted double"><ResponsiveContainer width="100%" height={200}>
    <BarChart data={data} margin={margin}>{grid}{xAxis}{yAxis}<Tooltip contentStyle={tooltipStyle} cursor={{ fill: '#ffffff0d' }} formatter={(value, name) => [`${value} min`, name]}/><Legend wrapperStyle={{ fontSize: 11, color: '#9cafaa' }}/>
      <Bar name="Moderate" dataKey="moderate" stackId="i" fill="#8bc59c"/>
      <Bar name="Vigorous ×2" dataKey="vigorous" stackId="i" fill="#d8b78e" radius={[4, 4, 0, 0]}/></BarChart>
  </ResponsiveContainer></div>
}
