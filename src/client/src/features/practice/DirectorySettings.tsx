import { roleLabels, staffRoles } from '../auth/staff-session';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { ApiError } from '../../lib/http';
import { AvailabilityEditor } from './AvailabilityEditor';
import {
  readDirectory,
  saveDirectoryEntry,
  type Directory,
  type DirectoryEntry,
} from './practice-api';

const directoryTitles = {
  staff: ['Staff accounts', 'staff account'],
  providers: ['Providers', 'provider'],
  operatories: ['Operatories', 'operatory'],
  'appointment-types': ['Appointment types', 'appointment type'],
  procedures: ['Procedure catalog', 'procedure'],
} as const;

export function DirectorySettings({ directory }: { directory: Directory }) {
  const [editing, setEditing] = useState<DirectoryEntry | 'new' | null>(null);
  const [availability, setAvailability] = useState<DirectoryEntry | null>(null);
  const [saved, setSaved] = useState(false);
  const query = useQuery({
    queryKey: ['settings-directory', directory],
    queryFn: ({ signal }) => readDirectory(directory, signal),
  });
  const [title, noun] = directoryTitles[directory];

  if (query.isPending) return <p role="status">Loading {title.toLowerCase()}…</p>;
  if (query.isError)
    return (
      <div>
        <p role="alert" className="error">
          Unable to load {title.toLowerCase()}.
        </p>
        <button className="secondary-button" onClick={() => void query.refetch()}>
          Try again
        </button>
      </div>
    );
  if (availability)
    return <AvailabilityEditor provider={availability} close={() => setAvailability(null)} />;

  return (
    <section className="surface">
      <div className="section-heading directory-heading">
        <h2>{title}</h2>
        {!editing && (
          <button
            className="primary-button"
            onClick={() => {
              setSaved(false);
              setEditing('new');
            }}
          >
            <Plus size={17} aria-hidden="true" /> Add {noun}
          </button>
        )}
      </div>
      {saved && (
        <p className="table-message" role="status">
          Changes saved.
        </p>
      )}
      {editing && (
        <DirectoryEditor
          key={editing === 'new' ? 'new' : editing.id}
          directory={directory}
          entry={editing === 'new' ? undefined : editing}
          close={(didSave) => {
            setSaved(didSave);
            setEditing(null);
          }}
        />
      )}
      {!query.data.length && <p className="table-message">No {title.toLowerCase()} configured.</p>}
      {query.data.length > 0 && (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th scope="col">Name</th>
                <th scope="col">Status</th>
                <th scope="col">Actions</th>
              </tr>
            </thead>
            <tbody>
              {query.data.map((entry) => (
                <tr key={entry.id}>
                  <td>
                    <strong>
                      {entry.color && (
                        <span
                          className="legend-swatch inline-swatch"
                          style={{ background: entry.color }}
                        />
                      )}
                      {entry.displayName ?? entry.name}
                    </strong>
                    <span className="record-reference">
                      {entry.username && `${entry.username} · ${entry.role ?? ''}`}
                      {entry.code && `${entry.code} · $${entry.fee} · ${entry.durationMinutes} min`}
                      {entry.defaultDurationMinutes && `${entry.defaultDurationMinutes} min`}
                    </span>
                  </td>
                  <td>
                    <span className={entry.active ? 'status-active' : 'status-inactive'}>
                      {entry.active ? 'Active' : 'Inactive'}
                    </span>
                  </td>
                  <td>
                    <div className="inline-actions">
                      <button
                        className="secondary-button"
                        disabled={!!editing}
                        onClick={() => {
                          setSaved(false);
                          setEditing(entry);
                        }}
                      >
                        Edit
                      </button>
                      {directory === 'providers' && (
                        <button
                          className="secondary-button"
                          disabled={!!editing}
                          onClick={() => setAvailability(entry)}
                        >
                          Availability
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

type FormValues = {
  name: string;
  displayName: string;
  username: string;
  role: string;
  password: string;
  staffId: string;
  active: boolean;
  defaultDurationMinutes: number;
  color: string;
  code: string;
  fee: string;
  durationMinutes: number;
  requiresTooth: boolean;
  requiresSurface: boolean;
};

function DirectoryEditor({
  directory,
  entry,
  close,
}: {
  directory: Directory;
  entry?: DirectoryEntry;
  close: (didSave: boolean) => void;
}) {
  const queryClient = useQueryClient();
  const staff = useQuery({
    queryKey: ['settings-directory', 'staff'],
    queryFn: ({ signal }) => readDirectory('staff', signal),
    enabled: directory === 'providers' && !entry,
  });
  const { register, handleSubmit } = useForm<FormValues>({
    defaultValues: {
      name: entry?.name ?? '',
      displayName: entry?.displayName ?? '',
      username: entry?.username ?? '',
      role: entry?.role ?? 'FrontDesk',
      password: '',
      staffId: entry?.staffId ?? '',
      active: entry?.active ?? true,
      defaultDurationMinutes: entry?.defaultDurationMinutes ?? 30,
      color: entry?.color ?? '#9cc3e6',
      code: entry?.code ?? '',
      fee: entry?.fee ?? '',
      durationMinutes: entry?.durationMinutes ?? 30,
      requiresTooth: entry?.requiresTooth ?? false,
      requiresSurface: entry?.requiresSurface ?? false,
    },
  });
  const mutation = useMutation({
    gcTime: 0,
    mutationFn: (values: FormValues) =>
      saveDirectoryEntry(directory, requestBody(directory, values, entry), entry),
    onSuccess: async () => {
      await queryClient.invalidateQueries({ queryKey: ['settings-directory'] });
      await queryClient.invalidateQueries({ queryKey: ['providers'] });
      close(true);
    },
  });
  const [, noun] = directoryTitles[directory];

  return (
    <form className="directory-editor" onSubmit={handleSubmit((values) => mutation.mutate(values))}>
      <h3>
        {entry ? 'Edit' : 'Add'} {noun}
      </h3>
      <div className="form-grid">
        {directory !== 'providers' && (
          <div className="field">
            <label htmlFor="directory-name">Name</label>
            <input id="directory-name" required maxLength={200} {...register('name')} />
          </div>
        )}
        {directory === 'providers' && (
          <>
            <div className="field">
              <label htmlFor="directory-display-name">Display name</label>
              <input
                id="directory-display-name"
                required
                maxLength={200}
                {...register('displayName')}
              />
            </div>
            {!entry && (
              <div className="field">
                <label htmlFor="directory-staff">Clinical staff account</label>
                <select id="directory-staff" required {...register('staffId')}>
                  <option value="">Select a staff account</option>
                  {staff.data
                    ?.filter(
                      (person) =>
                        person.active &&
                        (person.role === 'ClinicalProvider' || person.role === 'Hygienist'),
                    )
                    .map((person) => (
                      <option key={person.id} value={person.id}>
                        {person.name} ({person.username})
                      </option>
                    ))}
                </select>
                {staff.isPending && <span role="status">Loading staff accounts…</span>}
                {staff.isError && (
                  <span className="error" role="alert">
                    Unable to load staff accounts.
                  </span>
                )}
              </div>
            )}
          </>
        )}
        {directory === 'staff' && (
          <>
            <div className="field">
              <label htmlFor="directory-username">Username</label>
              <input
                id="directory-username"
                required
                maxLength={256}
                autoComplete="off"
                {...register('username')}
              />
            </div>
            <div className="field">
              <label htmlFor="directory-role">Role</label>
              <select id="directory-role" {...register('role')}>
                {staffRoles.map((role) => (
                  <option key={role} value={role}>
                    {roleLabels[role]}
                  </option>
                ))}
              </select>
            </div>
            <div className="field">
              <label htmlFor="directory-password">
                {entry ? 'New password (optional)' : 'Initial password'}
              </label>
              <input
                id="directory-password"
                type="password"
                autoComplete="new-password"
                required={!entry}
                minLength={12}
                maxLength={256}
                {...register('password')}
              />
            </div>
          </>
        )}
        {directory === 'appointment-types' && (
          <div className="field">
            <label htmlFor="directory-default-duration">Default duration (minutes)</label>
            <input
              id="directory-default-duration"
              type="number"
              min={1}
              max={1440}
              required
              {...register('defaultDurationMinutes', { valueAsNumber: true })}
            />
          </div>
        )}
        {directory === 'appointment-types' && (
          <div className="field">
            <label htmlFor="directory-color">Calendar colour</label>
            <input id="directory-color" type="color" {...register('color')} />
          </div>
        )}
        {directory === 'procedures' && (
          <>
            <div className="field">
              <label htmlFor="directory-code">Code</label>
              <input
                id="directory-code"
                required
                maxLength={20}
                aria-describedby="directory-code-hint"
                {...register('code')}
              />
              <small id="directory-code-hint" className="muted">
                A CDT code such as D2391, or a short in-house code such as FIT for work with no CDT
                code. Composite codes follow the surfaces: list D2391 once and the system picks
                D2391 to D2394, or D2330 to D2335 on a front tooth.
              </small>
            </div>
            <div className="field">
              <label htmlFor="directory-fee">Fee (USD)</label>
              <input
                id="directory-fee"
                required
                inputMode="decimal"
                pattern="[0-9]+([.][0-9]{1,2})?"
                {...register('fee')}
              />
            </div>
            <div className="field">
              <label htmlFor="directory-duration">Duration (minutes)</label>
              <input
                id="directory-duration"
                required
                type="number"
                min={1}
                max={1440}
                {...register('durationMinutes', { valueAsNumber: true })}
              />
            </div>
            <label className="checkbox">
              <input type="checkbox" {...register('requiresTooth')} /> Requires tooth
            </label>
            <label className="checkbox">
              <input type="checkbox" {...register('requiresSurface')} /> Requires tooth surface
            </label>
          </>
        )}
      </div>
      <label className="checkbox">
        <input type="checkbox" {...register('active')} /> Active
      </label>
      {mutation.isError && (
        <p className="error" role="alert">
          {mutation.error instanceof ApiError
            ? mutation.error.message
            : `Unable to save this ${noun}.`}
        </p>
      )}
      <div className="inline-actions">
        <button className="primary-button" disabled={mutation.isPending}>
          {mutation.isPending ? 'Saving…' : `Save ${noun}`}
        </button>
        <button className="secondary-button" type="button" onClick={() => close(false)}>
          Cancel
        </button>
      </div>
    </form>
  );
}

function requestBody(directory: Directory, values: FormValues, entry?: DirectoryEntry) {
  const active = values.active;
  const name = values.name;
  switch (directory) {
    case 'providers':
      return { staffId: entry?.staffId ?? values.staffId, displayName: values.displayName, active };
    case 'staff':
      return {
        name,
        username: values.username,
        role: values.role,
        password: values.password || null,
        active,
      };
    case 'appointment-types':
      return {
        name,
        defaultDurationMinutes: values.defaultDurationMinutes,
        color: values.color,
        active,
      };
    case 'procedures':
      return {
        name,
        code: values.code,
        fee: values.fee,
        durationMinutes: values.durationMinutes,
        requiresTooth: values.requiresTooth,
        requiresSurface: values.requiresSurface,
        active,
      };
    case 'operatories':
      return { name, active };
  }
}
