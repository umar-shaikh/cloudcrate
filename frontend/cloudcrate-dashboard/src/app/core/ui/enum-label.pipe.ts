import { Pipe, PipeTransform } from '@angular/core';

const LABELS: Record<string, string> = {
  KubernetesApiUnavailable: 'Kubernetes API unavailable',
  ProvisioningFailed: 'Provisioning failed',
  ImagePullFailed: 'Image pull failed',
  ApplicationStartupFailure: 'Application startup failure',
  ReadinessTimeout: 'Readiness timeout',
  CleanupFailed: 'Cleanup failed',
  ProvisioningStarted: 'Provisioning started',
  ProvisioningSucceeded: 'Provisioning succeeded',
  BecameUnhealthy: 'Became unhealthy',
  DeletionRequested: 'Deletion requested',
  CleanupSucceeded: 'Cleanup succeeded',
  ManualDelete: 'Manual delete',
};

@Pipe({ name: 'enumLabel' })
export class EnumLabelPipe implements PipeTransform {
  transform(value: string | null | undefined): string {
    if (!value) {
      return '—';
    }
    if (LABELS[value]) {
      return LABELS[value];
    }
    return value
      .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
      .replace(/^./, (character) => character.toUpperCase());
  }
}
