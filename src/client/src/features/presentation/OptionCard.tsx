import { CalendarClock, Clock, Printer, Truck, PauseCircle, Stethoscope } from 'lucide-react';
import { usd, type CaseOption, type OptionKind } from './presentation-api';

const icons: Record<OptionKind, typeof Printer> = {
  SameDay: Printer,
  Lab: Truck,
  InOffice: Stethoscope,
  Defer: PauseCircle,
};

/** One line per option for the doctor's review. */
export function OptionSummary({ option }: { option: CaseOption }) {
  const Icon = icons[option.kind];
  return (
    <div className="option-summary" data-available={option.available}>
      <Icon size={16} aria-hidden="true" />
      <span>
        <strong>{option.title}</strong>
        {option.readyText ? ` · ready ${option.readyText}` : ''}
        {option.times[0] ? ` · soonest visit ${option.times[0].text}` : ''}
        {option.estimate ? ` · you pay ${usd(option.estimate.patientPays)}` : ''}
        {!option.available && option.note ? ` · ${option.note}` : ''}
      </span>
    </div>
  );
}

/** A patient-facing choice: what you get, when, and what it costs after the insurance estimate. */
export function OptionCard({
  option,
  selected,
  months,
  disabled,
  onSelect,
  onMonths,
}: {
  option: CaseOption;
  selected: boolean;
  months: number;
  disabled?: boolean;
  onSelect: () => void;
  onMonths: (months: number) => void;
}) {
  const Icon = icons[option.kind];
  const estimate = option.estimate;
  const unavailable = !option.available;

  return (
    <div
      className="option-card"
      data-selected={selected || undefined}
      data-kind={option.kind}
      data-unavailable={unavailable || undefined}
    >
      <button
        type="button"
        className="option-choose"
        aria-pressed={selected}
        disabled={unavailable || disabled}
        onClick={onSelect}
      >
        <span className="option-title">
          <Icon size={20} aria-hidden="true" /> {option.title}
        </span>
        <span className="option-description">{option.description}</span>
        {option.readyText && (
          <span className="option-ready">
            <Clock size={15} aria-hidden="true" /> Ready {option.readyText}
          </span>
        )}
        {option.fittingText && <span className="option-fitting">{option.fittingText}</span>}
        {option.times.length > 0 && (
          <span className="option-times">
            <span className="option-ready">
              <CalendarClock size={15} aria-hidden="true" />
              {option.kind === 'Lab' ? 'Soonest fitting' : 'Soonest visit'} {option.times[0].text}
            </span>
            <span className="option-fitting">with {option.times[0].providerName}</span>
            {option.times.length > 1 && (
              <span className="option-fitting">
                Also open{' '}
                {option.times
                  .slice(1)
                  .map((time) => time.text)
                  .join(' or ')}
              </span>
            )}
          </span>
        )}
        {estimate ? (
          <span className="option-price">
            <span className="option-you-pay">{usd(estimate.patientPays)}</span>
            <span className="option-price-label">your estimated share</span>
          </span>
        ) : (
          option.kind === 'Defer' && (
            <span className="option-price option-price-label">No cost today</span>
          )
        )}
        {unavailable && option.note && <span className="option-note">{option.note}</span>}
      </button>
      {estimate && (
        <dl className="estimate-lines">
          {estimate.lines.map((line) => (
            <div key={line.label}>
              <dt>{line.label}</dt>
              <dd>{usd(line.amount)}</dd>
            </div>
          ))}
        </dl>
      )}
      {selected && option.payments.length > 1 && (
        <label className="field option-payments">
          <span>How would you like to pay?</span>
          <select
            value={months}
            disabled={disabled}
            onChange={(event) => onMonths(Number(event.target.value))}
          >
            {option.payments.map((payment) => (
              <option key={payment.months} value={payment.months}>
                {payment.label}
              </option>
            ))}
          </select>
        </label>
      )}
    </div>
  );
}
