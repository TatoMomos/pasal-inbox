import { Service, computed } from '@angular/core';
import { httpResource } from '@angular/common/http';

export type ApiHealth = 'checking' | 'healthy' | 'unavailable';

/** Reports whether the Pasal Inbox API is reachable. */
@Service()
export class ApiStatus {
  private readonly health = httpResource.text(() => '/health');

  readonly status = computed<ApiHealth>(() => {
    if (this.health.isLoading()) {
      return 'checking';
    }
    return this.health.hasValue() && this.health.value() === 'Healthy' ? 'healthy' : 'unavailable';
  });
}
