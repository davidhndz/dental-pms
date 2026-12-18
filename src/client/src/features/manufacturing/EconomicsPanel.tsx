import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DateTime } from 'luxon';
import { useState } from 'react';
import {
  loadEconomics,
  productionKey,
  saveCostSettings,
  type CostSettings,
  type Economics,
} from './production-api';

const money = new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' });
const wholeMoney = new Intl.NumberFormat('en-US', {
  style: 'currency',
  currency: 'USD',
  maximumFractionDigits: 0,
});

const settingLabels: [keyof CostSettings, string][] = [
  ['staffHourly', 'Staff cost per hour (estimate)'],
  ['equipmentPrice', 'Equipment price (SprintRay page: $20,000)'],
  ['annualConsumables', 'Consumables per year (page: $500)'],
  ['printsPerYear', 'Prints per year (estimate)'],
  ['protectionPlanAnnual', 'Protection plan per year from year 2 (page: $1,750)'],
  ['vatCost', 'Resin vat cost (estimate)'],
  ['vatLifePrints', 'Prints per vat (estimate)'],
  ['shipping', 'Lab shipping (page: $25)'],
  ['rushFee', 'Rush fee (page: $75)'],
  ['rushRate', 'Rush rate (page: 0.20)'],
  ['remakeCost', 'Remake cost (page: $150)'],
  ['remakeRate', 'Remake rate (page: 0.038)'],
];

/** Administrator view of what each appliance costs to make in the practice, against sending it to a lab. */
export function EconomicsPanel() {
  const [days, setDays] = useState(30);
  const now = DateTime.now();
  const to =
    now.plus({ days: 1 }).startOf('day').toUTC().toISO({ suppressMilliseconds: true }) ?? '';
  const from =
    now.minus({ days }).startOf('day').toUTC().toISO({ suppressMilliseconds: true }) ?? '';
  const report = useQuery({
    queryKey: [...productionKey, 'economics', days],
    queryFn: ({ signal }) => loadEconomics(from, to, signal),
  });

  return (
    <div className="economics-panel">
      <div className="inline-actions">
        <label>
          Period
          <select value={days} onChange={(event) => setDays(Number(event.target.value))}>
            <option value={7}>Last 7 days</option>
            <option value={30}>Last 30 days</option>
            <option value={90}>Last 90 days</option>
            <option value={365}>Last year</option>
          </select>
        </label>
      </div>
      {report.isPending && <p role="status">Loading economics…</p>}
      {report.isError && <p role="alert">Unable to load economics.</p>}
      {report.data && <Report data={report.data} />}
    </div>
  );
}

function Report({ data }: { data: Economics }) {
  const { totals, payback } = data;
  const kpis: [string, string][] = [
    ['Appliances made', String(totals.units)],
    ['Average cost to make', money.format(totals.avgCost)],
    ['Average lab price', money.format(totals.avgLabCost)],
    ['Saved versus a lab', wholeMoney.format(totals.savings)],
    ['Margin after cost', wholeMoney.format(totals.margin)],
    ['Reprint rate', `${(totals.reprintRate * 100).toFixed(1)}%`],
    ['Staff touch time per unit', `${totals.touchMinutesPerUnit} min`],
    [
      'Printer use',
      `${totals.printerHours} h (${Math.round(totals.utilization * 100)}% of a 12-hour day)`,
    ],
  ];

  return (
    <>
      <ul className="kpi-row" aria-label="Key figures">
        {kpis.map(([label, value]) => (
          <li key={label}>
            <span className="muted">{label}</span>
            <strong>{value}</strong>
          </li>
        ))}
      </ul>

      <section className="panel" aria-label="Payback">
        <h2>Payback on the printer</h2>
        <p>
          {payback.monthsToBreakEven === null
            ? 'No savings yet, so no break-even date.'
            : payback.monthsToBreakEven === 0
              ? 'The equipment has paid for itself.'
              : `About ${payback.monthsToBreakEven} months to go at ${wholeMoney.format(payback.monthlySavings)} saved per month.`}{' '}
          <span className="muted">
            Saved so far {wholeMoney.format(payback.savingsToDate)}
            {payback.protectionPlanCosts > 0
              ? `, less ${wholeMoney.format(payback.protectionPlanCosts)} protection plan`
              : ''}{' '}
            of {wholeMoney.format(payback.equipmentPrice)}.
          </span>
        </p>
        <PaybackChart payback={payback} />
      </section>

      <section className="panel" aria-label="Cost by appliance">
        <h2>By appliance</h2>
        {data.appliances.length === 0 ? (
          <p className="muted">No appliances were finished in this period.</p>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>Appliance</th>
                <th>Made</th>
                <th>Fee</th>
                <th>Cost to make</th>
                <th>Lab price</th>
                <th>Saved</th>
                <th>Margin</th>
                <th>Resin</th>
              </tr>
            </thead>
            <tbody>
              {data.appliances.map((row) => (
                <tr key={row.name}>
                  <td>{row.name}</td>
                  <td>{row.units}</td>
                  <td>{wholeMoney.format(row.revenue)}</td>
                  <td>{money.format(row.avgCost)} each</td>
                  <td>{money.format(row.avgLabCost)} each</td>
                  <td>{wholeMoney.format(row.savings)}</td>
                  <td>{wholeMoney.format(row.margin)}</td>
                  <td>{Math.round(row.resinMl)} mL</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>

      <section className="panel" aria-label="Resin spend">
        <h2>Resin spend</h2>
        {data.resins.length === 0 ? (
          <p className="muted">No resin used in this period.</p>
        ) : (
          <ul className="resin-spend">
            {data.resins.map((row) => (
              <li key={row.name}>
                <span>{row.name}</span>
                <span>
                  {Math.round(row.ml)} mL · {money.format(row.cost)}
                </span>
              </li>
            ))}
          </ul>
        )}
      </section>

      <SettingsForm settings={data.settings} />
      <p className="muted">
        Figures marked page come from SprintRay&apos;s published Pro 2 cost page (vendor marketing).
        Everything else, including resin used per appliance, lab fees, staff cost and vat life, is a
        demo estimate you can change below.
      </p>
    </>
  );
}

function PaybackChart({ payback }: { payback: Economics['payback'] }) {
  const points = payback.series;
  if (points.length === 0) {
    return <p className="muted">Finished appliances will appear here.</p>;
  }

  const width = 560;
  const height = 150;
  const top = Math.max(payback.equipmentPrice, ...points.map((point) => point.cumulative), 1);
  const x = (index: number) => 20 + (index / Math.max(1, points.length - 1)) * (width - 40);
  const y = (value: number) => height - 20 - (Math.max(0, value) / top) * (height - 40);
  const path = points.map((point, index) => `${x(index)},${y(point.cumulative)}`).join(' ');
  return (
    <svg
      className="payback-chart"
      viewBox={`0 0 ${width} ${height}`}
      role="img"
      aria-label={`Cumulative savings against the ${wholeMoney.format(payback.equipmentPrice)} equipment price`}
    >
      <line
        x1="20"
        x2={width - 20}
        y1={y(payback.equipmentPrice)}
        y2={y(payback.equipmentPrice)}
        className="goal"
      />
      <text x={width - 20} y={y(payback.equipmentPrice) - 4} textAnchor="end">
        Equipment price
      </text>
      <polyline points={path} fill="none" className="line" />
      {points.map((point, index) => (
        <circle key={point.month} cx={x(index)} cy={y(point.cumulative)} r="3.5">
          <title>{`${DateTime.fromISO(point.month).toFormat('LLL yyyy')}: ${wholeMoney.format(point.cumulative)} saved`}</title>
        </circle>
      ))}
    </svg>
  );
}

function SettingsForm({ settings }: { settings: CostSettings }) {
  const queryClient = useQueryClient();
  const [values, setValues] = useState<Record<string, string>>({});
  const [purchasedOn, setPurchasedOn] = useState<string | undefined>();
  const save = useMutation({
    mutationFn: saveCostSettings,
    onSuccess: () => {
      setValues({});
      return queryClient.invalidateQueries({ queryKey: productionKey });
    },
  });
  const current = (key: keyof CostSettings) => values[key] ?? String(settings[key]);

  return (
    <details className="panel">
      <summary>Cost assumptions</summary>
      <form
        className="cost-settings"
        onSubmit={(event) => {
          event.preventDefault();
          const next = { ...settings, purchasedOn: purchasedOn ?? settings.purchasedOn };
          for (const [key] of settingLabels) {
            (next as Record<string, string | number>)[key] = Number(current(key));
          }

          save.mutate(next);
        }}
      >
        <label>
          Equipment bought on
          <input
            type="date"
            value={purchasedOn ?? settings.purchasedOn}
            onChange={(event) => setPurchasedOn(event.target.value)}
          />
        </label>
        {settingLabels.map(([key, label]) => (
          <label key={key}>
            {label}
            <input
              type="number"
              min="0"
              step="any"
              value={current(key)}
              onChange={(event) => setValues({ ...values, [key]: event.target.value })}
            />
          </label>
        ))}
        <button className="primary-button" type="submit" disabled={save.isPending}>
          Save assumptions
        </button>
        {save.isError && (
          <p className="error" role="alert">
            {save.error.message}
          </p>
        )}
        {save.isSuccess && <p role="status">Saved.</p>}
      </form>
    </details>
  );
}
