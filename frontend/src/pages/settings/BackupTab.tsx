import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { downloadBackup, listBackups, runBackup } from '../../api/utility';
import { apiErrorMessage } from '../../api/client';
import { Banner, useBanner } from '../../components/Shared';
import { formatDateTime } from '../../lib/format';

const BACKUP_ICON = (
  <svg width="16" height="16" viewBox="0 0 20 20" fill="none">
    <ellipse cx="10" cy="5" rx="6.5" ry="2.4" stroke="currentColor" strokeWidth="1.4" />
    <path d="M3.5 5v10c0 1.3 2.9 2.4 6.5 2.4s6.5-1.1 6.5-2.4V5M3.5 10c0 1.3 2.9 2.4 6.5 2.4s6.5-1.1 6.5-2.4" stroke="currentColor" strokeWidth="1.4" />
  </svg>
);

export function BackupTab() {
  const queryClient = useQueryClient();
  const { banner, fail, succeed, clear } = useBanner();

  const backupsQuery = useQuery({ queryKey: ['backups'], queryFn: listBackups });

  const runBackupMutation = useMutation({
    mutationFn: runBackup,
    onSuccess: (entry) => {
      queryClient.invalidateQueries({ queryKey: ['backups'] });
      if (entry.status === 'Success') succeed(`Backup completed — ${((entry.sizeBytes ?? 0) / 1024 / 1024).toFixed(1)} MB.`);
      else fail(new Error('Backup failed — check the server-side backup directory configuration.'));
    },
    onError: fail,
  });

  const [downloadingId, setDownloadingId] = useState<string | null>(null);

  const download = async (id: string) => {
    setDownloadingId(id);
    try {
      await downloadBackup(id);
      succeed('Backup downloaded — save the .bak file somewhere safe.');
    } catch (err) {
      fail(new Error(apiErrorMessage(err)));
    } finally {
      setDownloadingId(null);
    }
  };

  return (
    <>
      <Banner banner={banner} onClear={clear} />
      <div className="card" style={{ maxWidth: 560 }}>
        <div className="card-head">
          <div className="card-title">Database Backup</div>
          <button className="btn btn-ghost" style={{ padding: '7px 12px', fontSize: 11.5 }} disabled={runBackupMutation.isPending} onClick={() => runBackupMutation.mutate()}>
            {runBackupMutation.isPending ? <span className="spinner" /> : 'Backup Now'}
          </button>
        </div>
        {(backupsQuery.data ?? []).slice(0, 5).map((b) => (
          <div className="util-row" key={b.id}>
            <div style={{ display: 'flex', alignItems: 'center', gap: 11 }}>
              <div className="util-ico">{BACKUP_ICON}</div>
              <div>
                <div className="util-name">{formatDateTime(b.backupAtUtc)}</div>
                <div className="util-sub">{b.sizeBytes ? `${(b.sizeBytes / 1024 / 1024).toFixed(1)} MB` : 'No size recorded'}</div>
              </div>
            </div>
            {b.status === 'Success' ? (
              <button
                className="btn btn-ghost"
                style={{ padding: '6px 12px', fontSize: 11.5 }}
                disabled={downloadingId === b.id}
                onClick={() => download(b.id)}
              >
                {downloadingId === b.id ? <span className="spinner" /> : 'Download .bak'}
              </button>
            ) : (
              <span className="badge badge-danger">Failed</span>
            )}
          </div>
        ))}
        {(backupsQuery.data ?? []).length === 0 && <div className="page-sub">No backups taken yet.</div>}
      </div>
    </>
  );
}