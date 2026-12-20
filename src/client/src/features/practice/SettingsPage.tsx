import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { AuditPage } from '../audit/AuditPage';
import { ApplianceSettings } from './ApplianceSettings';
import { ChartSettings } from './ChartSettings';
import { DirectorySettings } from './DirectorySettings';
import { FeeScheduleSettings } from './FeeScheduleSettings';
import { InsuranceSettings } from '../insurance/InsuranceSettings';
import { LabSettings } from './LabSettings';
import { NoteTemplateSettings } from './NoteTemplateSettings';
import { PracticeSettings } from './PracticeSettings';
import type { Directory } from './practice-api';

const sections = [
  ['practice', 'Practice'],
  ['staff', 'Staff'],
  ['providers', 'Providers'],
  ['operatories', 'Operatories'],
  ['appointment-types', 'Appointment types'],
  ['procedures', 'Procedures'],
  ['fees', 'Fee schedules'],
  ['insurance', 'Insurance'],
  ['chart', 'Chart'],
  ['notes', 'Note templates'],
  ['labs', 'Outside labs'],
  ['appliances', 'Appliances'],
  ['audit', 'Audit log'],
] as const;

export function SettingsPage() {
  const [params] = useSearchParams();
  const [section, setSection] = useState<
    | 'practice'
    | 'appliances'
    | 'chart'
    | 'notes'
    | 'labs'
    | 'fees'
    | 'insurance'
    | 'audit'
    | Directory
  >(params.get('section') === 'audit' ? 'audit' : 'practice');

  return (
    <main className="workspace-content">
      <h1>Settings</h1>
      <nav className="workspace-tabs" aria-label="Practice settings">
        {sections.map(([id, label]) => (
          <button
            key={id}
            aria-pressed={section === id}
            className={section === id ? 'selected' : ''}
            onClick={() => setSection(id)}
          >
            {label}
          </button>
        ))}
      </nav>
      {section === 'practice' ? (
        <PracticeSettings />
      ) : section === 'appliances' ? (
        <ApplianceSettings />
      ) : section === 'chart' ? (
        <ChartSettings />
      ) : section === 'notes' ? (
        <NoteTemplateSettings />
      ) : section === 'labs' ? (
        <LabSettings />
      ) : section === 'fees' ? (
        <FeeScheduleSettings />
      ) : section === 'insurance' ? (
        <InsuranceSettings />
      ) : section === 'audit' ? (
        <AuditPage embedded />
      ) : (
        <DirectorySettings key={section} directory={section} />
      )}
    </main>
  );
}
