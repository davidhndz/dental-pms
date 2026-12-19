import { useState } from 'react';
import { ApplianceSettings } from './ApplianceSettings';
import { ChartSettings } from './ChartSettings';
import { DirectorySettings } from './DirectorySettings';
import { PracticeSettings } from './PracticeSettings';
import type { Directory } from './practice-api';

const sections = [
  ['practice', 'Practice'],
  ['staff', 'Staff'],
  ['providers', 'Providers'],
  ['operatories', 'Operatories'],
  ['appointment-types', 'Appointment types'],
  ['procedures', 'Procedures'],
  ['chart', 'Chart'],
  ['appliances', 'Appliances'],
] as const;

export function SettingsPage() {
  const [section, setSection] = useState<'practice' | 'appliances' | 'chart' | Directory>(
    'practice',
  );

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
      ) : (
        <DirectorySettings key={section} directory={section} />
      )}
    </main>
  );
}
