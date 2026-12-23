import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'app-not-found-page',
  imports: [RouterLink],
  template: `
    <div class="page">
      <div class="card empty-state not-found-card">
        <span class="not-found-code">404</span>
        <strong>This page does not exist</strong>
        <span>The link may be outdated, or the resource was removed from CloudCrate.</span>
        <a class="button button-primary" routerLink="/dashboard">Back to overview</a>
      </div>
    </div>
  `,
})
export class NotFoundPage {}
