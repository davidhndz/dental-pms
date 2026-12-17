import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useForm } from 'react-hook-form';
import { Link, useNavigate } from 'react-router';
import { ApiError } from '../../lib/http';
import {
  listProviders,
  patientFormSchema,
  savePatient,
  type Patient,
  type PatientFormValues,
} from './patient-api';

const fields = [
  { name: 'firstName', label: 'First name', type: 'text' },
  { name: 'lastName', label: 'Last name', type: 'text' },
  { name: 'birthDate', label: 'Date of birth', type: 'date' },
  { name: 'phone', label: 'Phone', type: 'tel' },
  { name: 'email', label: 'Email', type: 'email' },
  { name: 'responsibleParty', label: 'Responsible party', type: 'text' },
  { name: 'insuranceCarrier', label: 'Insurance carrier', type: 'text' },
  { name: 'insuranceMemberReference', label: 'Insurance member reference', type: 'text' },
] as const;

export function PatientForm({ patient }: { patient?: Patient }) {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const providers = useQuery({
    queryKey: ['providers', 'active'],
    queryFn: ({ signal }) => listProviders(signal),
  });
  const {
    register,
    handleSubmit,
    formState: { errors },
  } = useForm<PatientFormValues>({
    resolver: zodResolver(patientFormSchema),
    defaultValues: {
      firstName: patient?.firstName ?? '',
      lastName: patient?.lastName ?? '',
      birthDate: patient?.birthDate ?? '',
      phone: patient?.phone ?? '',
      email: patient?.email ?? '',
      responsibleParty: patient?.responsibleParty ?? '',
      primaryProviderId: patient?.primaryProviderId ?? '',
      insuranceCarrier: patient?.insuranceCarrier ?? '',
      insuranceMemberReference: patient?.insuranceMemberReference ?? '',
    },
  });
  const mutation = useMutation({
    mutationFn: (values: PatientFormValues) => savePatient(values, patient),
    onSuccess: async (saved) => {
      queryClient.setQueryData(['patient', saved.id], saved);
      await queryClient.invalidateQueries({ queryKey: ['patients'] });
      await navigate(`/patients/${saved.id}`);
    },
  });

  const cancelPath = patient ? `/patients/${patient.id}` : '/patients';

  return (
    <main className="workspace-content">
      <Link className="back-link" to={cancelPath}>
        ← {patient ? 'Patient profile' : 'Patients'}
      </Link>
      <h1>{patient ? 'Edit patient' : 'Register patient'}</h1>
      <form
        className="surface form-surface"
        noValidate
        onSubmit={handleSubmit((values) => mutation.mutate(values))}
      >
        <div className="form-grid">
          {fields.map(({ name, label, type }) => (
            <div className="field" key={name}>
              <label htmlFor={name}>{label}</label>
              <input
                id={name}
                type={type}
                aria-invalid={!!errors[name]}
                aria-describedby={errors[name] ? `${name}-error` : undefined}
                {...register(name)}
              />
              {errors[name] && (
                <span className="error" id={`${name}-error`}>
                  {errors[name]?.message}
                </span>
              )}
            </div>
          ))}
          <div className="field">
            <label htmlFor="primaryProviderId">Primary provider</label>
            <select id="primaryProviderId" {...register('primaryProviderId')}>
              <option value="">Unassigned</option>
              {patient?.primaryProviderId &&
                !providers.data?.some((provider) => provider.id === patient.primaryProviderId) && (
                  <option value={patient.primaryProviderId}>{patient.primaryProviderName}</option>
                )}
              {providers.data?.map((provider) => (
                <option key={provider.id} value={provider.id}>
                  {provider.displayName}
                </option>
              ))}
            </select>
            {providers.isPending && (
              <span className="muted" role="status">
                Loading providers…
              </span>
            )}
            {providers.isError && (
              <span className="error" role="alert">
                Unable to load providers.{' '}
                <button
                  type="button"
                  className="text-button"
                  onClick={() => void providers.refetch()}
                >
                  Retry
                </button>
              </span>
            )}
          </div>
        </div>
        {mutation.isError && (
          <p className="error" role="alert">
            {mutation.error instanceof ApiError
              ? mutation.error.message
              : 'Unable to save the patient.'}
          </p>
        )}
        <div className="inline-actions">
          <button className="primary-button" type="submit" disabled={mutation.isPending}>
            {mutation.isPending ? 'Saving…' : patient ? 'Save changes' : 'Register patient'}
          </button>
          <Link className="secondary-button" to={cancelPath}>
            Cancel
          </Link>
        </div>
      </form>
    </main>
  );
}
