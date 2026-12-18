import type { FormEvent, ReactNode } from 'react';

export type Submit = (action: () => Promise<unknown>) => void;

export function readForm(event: FormEvent<HTMLFormElement>) {
  event.preventDefault();
  return new FormData(event.currentTarget);
}

export function field(data: FormData, name: string) {
  return String(data.get(name) ?? '');
}

export function Choice({
  label,
  name,
  selected,
  items,
}: {
  label: string;
  name: string;
  selected?: string | null;
  items: { id: string; name: ReactNode }[];
}) {
  return (
    <label>
      {label}
      <select name={name} required defaultValue={selected ?? ''}>
        <option value="">Select</option>
        {items.map((item) => (
          <option key={item.id} value={item.id}>
            {item.name}
          </option>
        ))}
      </select>
    </label>
  );
}
