import { TestBed } from '@angular/core/testing';
import { ApplicationRef as ApplicationRefStable } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApiStatus } from './api-status';

describe('ApiStatus', () => {
  let service: ApiStatus;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(ApiStatus);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('reports healthy when the API answers Healthy', async () => {
    TestBed.tick();
    http.expectOne('/health').flush('Healthy');
    await TestBed.inject(ApplicationRefStable).whenStable();
    expect(service.status()).toBe('healthy');
  });

  it('reports unavailable when the API cannot be reached', async () => {
    TestBed.tick();
    http.expectOne('/health').flush('down', { status: 503, statusText: 'Service Unavailable' });
    await TestBed.inject(ApplicationRefStable).whenStable();
    expect(service.status()).toBe('unavailable');
  });
});
