import {
  ArcElement,
  BarElement,
  CategoryScale,
  Chart as ChartJS,
  Legend,
  LinearScale,
  LineElement,
  PointElement,
  Tooltip,
  type ChartData,
} from 'chart.js';
import { Bar, Line, Pie } from 'react-chartjs-2';
import type { CellValue, QueryResponse } from './api';

ChartJS.register(CategoryScale, LinearScale, BarElement, LineElement, PointElement, ArcElement, Tooltip, Legend);

const PALETTE = ['#0f6cbd', '#e3008c', '#00a37a', '#f7630c', '#8764b8', '#c19c00', '#038387', '#d13438', '#5c2e91', '#498205', '#ca5010', '#004e8c'];

export function formatCell(value: CellValue, dataType?: string): string {
  if (value === null) return '—';
  if (typeof value === 'number') {
    return value.toLocaleString(undefined, { maximumFractionDigits: 2 });
  }
  if (typeof value === 'string' && (dataType === 'DateTime' || dataType === 'DateTimeOffset' || dataType === 'DateOnly')) {
    const date = new Date(value);
    if (!Number.isNaN(date.getTime())) {
      return date.getUTCDate() === 1
        ? date.toLocaleDateString(undefined, { year: 'numeric', month: 'short', timeZone: 'UTC' })
        : date.toLocaleDateString(undefined, { timeZone: 'UTC' });
    }
  }
  return String(value);
}

export default function ResultChart({ result }: { result: QueryResponse }) {
  const { chart, columns, rows } = result;
  const index = (name?: string | null) => columns.findIndex((c) => c.name.toLowerCase() === (name ?? '').toLowerCase());

  if (chart.type === 'kpi') {
    return (
      <div className="kpis">
        {chart.valueColumns.map((name) => (
          <div className="kpi" key={name}>
            <span className="kpi-value">{formatCell(rows[0][index(name)])}</span>
            <span className="kpi-label">{name}</span>
          </div>
        ))}
      </div>
    );
  }

  if (chart.type === 'table' || !chart.labelColumn) return null;

  const labelIndex = index(chart.labelColumn);
  const labelType = columns[labelIndex]?.dataType;
  const labels = rows.map((row) => formatCell(row[labelIndex], labelType));
  const data: ChartData<'bar' | 'line' | 'pie', number[], string> = {
    labels,
    datasets: chart.valueColumns.map((name, i) => ({
      label: name,
      data: rows.map((row) => Number(row[index(name)] ?? 0)),
      backgroundColor: chart.type === 'pie' ? labels.map((_, j) => PALETTE[j % PALETTE.length]) : PALETTE[i % PALETTE.length],
      borderColor: PALETTE[i % PALETTE.length],
      tension: 0.25,
    })),
  };

  const options = {
    responsive: true,
    maintainAspectRatio: false,
    plugins: {
      legend: { display: chart.type === 'pie' || chart.valueColumns.length > 1 },
    },
  };

  return (
    <div className="chart">
      {chart.title && <h3>{chart.title}</h3>}
      <div className="chart-canvas">
        {chart.type === 'line' && <Line data={data as ChartData<'line', number[], string>} options={options} />}
        {chart.type === 'bar' && <Bar data={data as ChartData<'bar', number[], string>} options={options} />}
        {chart.type === 'pie' && <Pie data={data as ChartData<'pie', number[], string>} options={options} />}
      </div>
    </div>
  );
}
