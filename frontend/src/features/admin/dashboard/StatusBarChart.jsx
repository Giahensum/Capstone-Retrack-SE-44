import { Bar, BarChart, LabelList, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts';
import { EmptyState, ErrorState, LoadingState, Panel } from '../components/AdminUI';
import { sumRows } from './dashboardLogic';

const BAR = '#446900';

function ChartTooltip({ active, payload }) {
  if (!active || !payload?.length) return null;
  const row = payload[0].payload;
  return (
    <div className="rounded-lg border border-d-border-subtle bg-white px-3 py-2 shadow-lg">
      <p className="text-xs text-d-on-surface-variant">{row.label}</p>
      <p className="text-sm font-semibold text-d-on-surface">{row.value.toLocaleString('vi-VN')}</p>
    </div>
  );
}

/** Số lượng theo trạng thái: một chuỗi dữ liệu nên dùng một màu, nhãn và số hiện trực tiếp. */
export default function StatusBarChart({ icon, title, rows, loading, failed, emptyText, unit }) {
  return (
    <Panel icon={icon} title={title} className="min-w-0">
      {loading ? <LoadingState />
        : failed ? <div className="p-5"><ErrorState>Không tải được số liệu trạng thái.</ErrorState></div>
          : rows.length === 0 ? <EmptyState icon={icon} title={emptyText} />
            : (
              <div className="p-4">
                <p className="mb-2 text-xs text-d-on-surface-variant">Tổng {sumRows(rows).toLocaleString('vi-VN')} {unit}</p>
                <div aria-hidden="true" style={{ height: rows.length * 38 + 8 }}>
                  <ResponsiveContainer width="100%" height="100%">
                    <BarChart data={rows} layout="vertical" margin={{ top: 0, right: 40, bottom: 0, left: 0 }}>
                      <XAxis type="number" hide allowDecimals={false} />
                      <YAxis type="category" dataKey="label" width={128} interval={0} tick={{ fontSize: 11, fill: '#434b36' }} axisLine={{ stroke: '#dae5dc' }} tickLine={false} />
                      <Tooltip content={<ChartTooltip />} cursor={{ fill: 'rgba(68,105,0,.07)' }} />
                      <Bar dataKey="value" fill={BAR} barSize={14} radius={[0, 4, 4, 0]} minPointSize={3} isAnimationActive={false}>
                        <LabelList dataKey="value" position="right" fontSize={12} fontWeight={700} fill="#1b2d00" />
                      </Bar>
                    </BarChart>
                  </ResponsiveContainer>
                </div>
                <table className="sr-only">
                  <caption>{title}</caption>
                  <thead><tr><th scope="col">Trạng thái</th><th scope="col">Số lượng</th></tr></thead>
                  <tbody>{rows.map((r) => <tr key={r.label}><th scope="row">{r.label}</th><td>{r.value}</td></tr>)}</tbody>
                </table>
              </div>
            )}
    </Panel>
  );
}
