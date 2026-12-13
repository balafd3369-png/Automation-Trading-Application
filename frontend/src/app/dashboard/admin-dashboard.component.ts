import { DatePipe, DecimalPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  OnDestroy,
  OnInit,
  inject,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { catchError, forkJoin, of } from 'rxjs';
import { BoardService } from '../core/board.service';
import { AuthService } from '../core/auth.service';
import {
  AdminLoginHistoryEntry,
  AdminPlatformDashboard,
  AdminUserActivityRow,
} from '../core/user-dashboard.models';

const REFRESH_MS = 30_000;
const ONLINE_WINDOW_MS = 15 * 60_000;

@Component({
  selector: 'app-admin-dashboard',
  standalone: true,
  imports: [DecimalPipe, DatePipe, RouterLink],
  template: `
    <section class="admin">
      <div class="glow glow--a" aria-hidden="true"></div>
      <div class="glow glow--b" aria-hidden="true"></div>

      <header class="hero">
        <div class="hero-brand">
          <div class="hero-mark" aria-hidden="true">
            <svg viewBox="0 0 24 24"><path d="M12 2 3 6v6c0 5 3.8 9.3 9 10 5.2-.7 9-5 9-10V6l-9-4Z" /><path d="m8.5 12 2.5 2.5 4.5-5" /></svg>
          </div>
          <div>
            <p class="eyebrow">Trade with Beast · Admin only</p>
            <h1>Admin command center</h1>
            <p class="hero-sub">Users, sessions and platform health for everyone on this server.</p>
          </div>
        </div>
        <div class="hero-side">
          <div class="hero-meta">
            <span class="live-dot" [class.live-dot--busy]="loading" aria-hidden="true"></span>
            @if (dash) {
              <span>Updated {{ dash.updatedAt | date: 'd MMM, h:mm:ss a' }}</span>
            } @else {
              <span>Loading…</span>
            }
            <button type="button" class="btn btn--ghost" [disabled]="loading" (click)="refresh()">
              <svg viewBox="0 0 24 24" aria-hidden="true" [class.spin]="loading"><path d="M20 11a8 8 0 1 0-2.3 5.7" /><path d="M20 4v7h-7" /></svg>
              Refresh
            </button>
          </div>
          <nav class="hero-nav" aria-label="Admin navigation">
            <a routerLink="/market" class="btn">Market</a>
            <a routerLink="/admin/monitoring" class="btn">System monitoring</a>
            <a routerLink="/operations/risk" class="btn">Operations</a>
            <a routerLink="/admin/open-vs-zones" class="btn">Open vs zones</a>
            <button type="button" class="btn btn--danger" (click)="logout()">Logout</button>
          </nav>
        </div>
      </header>

      @if (error && !dash) {
        <div class="panel state">
          <p>Couldn't load the admin dashboard. {{ error }}</p>
          <button type="button" class="btn" (click)="refresh()">Try again</button>
        </div>
      } @else if (!dash) {
        <div class="kpis">
          @for (i of skeleton; track i) {
            <div class="kpi kpi--skeleton"><span></span><strong></strong></div>
          }
        </div>
      } @else {
        <div class="broker" [class.broker--ok]="dash.brokerConnected">
          <div class="broker-icon" aria-hidden="true">
            <svg viewBox="0 0 24 24"><path d="M5 12.5a10 10 0 0 1 14 0" /><path d="M8.5 16a5 5 0 0 1 7 0" /><circle cx="12" cy="19.5" r="1" /><path d="M2 9a14.5 14.5 0 0 1 20 0" /></svg>
          </div>
          <div class="broker-text">
            <strong>m.Stock market feed · {{ dash.brokerConnected ? 'Connected' : 'Disconnected' }}</strong>
            <span>
              @if (dash.brokerConnected) {
                Live prices are flowing to every user's charts and option chains.
              } @else {
                Everyone sees demo prices until an admin connects m.Stock with today's OTP.
              }
            </span>
          </div>
          @if (!dash.brokerConnected) {
            <a routerLink="/market" class="btn btn--primary">Connect m.Stock</a>
          }
        </div>

        <div class="kpis">
          <div class="kpi kpi--violet">
            <div class="kpi-head">
              <span>Total users</span>
              <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="9" cy="8" r="3.5" /><path d="M2.5 20a6.5 6.5 0 0 1 13 0" /><path d="M16 4.5a3.5 3.5 0 0 1 0 7M21.5 20a6.5 6.5 0 0 0-4-6" /></svg>
            </div>
            <strong>{{ dash.totalUsers }}</strong>
            <small>{{ adminCount }} admin · {{ dash.totalUsers - adminCount }} trader</small>
          </div>
          <div class="kpi kpi--blue">
            <div class="kpi-head">
              <span>Active accounts</span>
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20 6 9 17l-5-5" /></svg>
            </div>
            <strong>{{ dash.activeUsers }}</strong>
            <div class="bar"><i [style.width.%]="pct(dash.activeUsers, dash.totalUsers)"></i></div>
            <small>{{ pct(dash.activeUsers, dash.totalUsers) | number: '1.0-0' }}% of all accounts</small>
          </div>
          <div class="kpi kpi--green">
            <div class="kpi-head">
              <span>Online now</span>
              <span class="pulse" aria-hidden="true"></span>
            </div>
            <strong>{{ dash.onlineUsers }}</strong>
            <div class="bar"><i [style.width.%]="pct(dash.onlineUsers, dash.totalUsers)"></i></div>
            <small>Active in the last 15 minutes</small>
          </div>
          <div class="kpi kpi--amber">
            <div class="kpi-head">
              <span>Logins today</span>
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4" /><path d="m10 17 5-5-5-5" /><path d="M15 12H3" /></svg>
            </div>
            <strong>{{ dash.todaysLogins }}</strong>
            <small>Since midnight IST</small>
          </div>
          <div class="kpi kpi--pink">
            <div class="kpi-head">
              <span>Paper trades today</span>
              <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 17 9 11l4 4 8-8" /><path d="M14 7h7v7" /></svg>
            </div>
            <strong>{{ dash.paperTradesToday }}</strong>
            <small>Across all users</small>
          </div>
          <div class="kpi kpi--cyan">
            <div class="kpi-head">
              <span>Open paper positions</span>
              <svg viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="4" width="18" height="16" rx="2" /><path d="M3 10h18M9 4v16" /></svg>
            </div>
            <strong>{{ dash.openPaperPositions }}</strong>
            <small>Currently held</small>
          </div>
        </div>

        <div class="split">
          <div class="panel">
            <div class="panel-head">
              <h2>Top traders</h2>
              <span class="chip">Last 3 months · paper</span>
            </div>
            @if (dash.topUsers.length) {
              <ol class="leaders">
                @for (u of dash.topUsers; track u.userId; let i = $index) {
                  <li>
                    <span class="rank" [class.rank--1]="i === 0" [class.rank--2]="i === 1" [class.rank--3]="i === 2">{{ i + 1 }}</span>
                    <span class="avatar" [style.background]="avatarColor(u.email)">{{ initials(u.displayName) }}</span>
                    <span class="who">
                      <strong>{{ u.displayName }}</strong>
                      <small>{{ u.email }}</small>
                    </span>
                    <span class="trades">{{ u.tradeCount }} <small>trades</small></span>
                    <span class="pnl" [class.pnl--up]="u.netPnL > 0" [class.pnl--down]="u.netPnL < 0">
                      {{ u.netPnL > 0 ? '+' : '' }}₹{{ u.netPnL | number: '1.2-2' }}
                    </span>
                  </li>
                }
              </ol>
            } @else {
              <p class="empty">No paper trades yet.</p>
            }
          </div>

          <div class="panel">
            <div class="panel-head">
              <h2>Recent logins</h2>
              <span class="chip">Latest {{ logins.length }}</span>
            </div>
            @if (logins.length) {
              <ul class="timeline">
                @for (l of logins; track l.id) {
                  <li>
                    <span class="avatar avatar--sm" [style.background]="avatarColor(l.email)">{{ initials(nameFor(l)) }}</span>
                    <span class="who">
                      <strong>{{ nameFor(l) }}</strong>
                      <small>{{ l.email }}@if (l.ipAddress) { · {{ l.ipAddress }} }</small>
                    </span>
                    <span class="when" [title]="l.at | date: 'd MMM y, h:mm:ss a'">{{ relative(l.at) }}</span>
                  </li>
                }
              </ul>
            } @else {
              <p class="empty">No logins recorded yet.</p>
            }
          </div>
        </div>

        <div class="panel">
          <div class="panel-head">
            <h2>All users</h2>
            <span class="chip">{{ users.length }} accounts</span>
          </div>
          <div class="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>User</th>
                  <th>Role</th>
                  <th>Status</th>
                  <th>Last login</th>
                  <th class="num">Trades</th>
                </tr>
              </thead>
              <tbody>
                @for (u of users; track u.userId) {
                  <tr>
                    <td>
                      <span class="user-cell">
                        <span class="avatar avatar--sm" [style.background]="avatarColor(u.email)">{{ initials(u.displayName) }}</span>
                        <span class="who">
                          <strong>{{ u.displayName }}</strong>
                          <small>{{ u.email }}</small>
                        </span>
                      </span>
                    </td>
                    <td>
                      <span class="role" [class.role--admin]="u.role === 'Admin'">{{ u.role }}</span>
                    </td>
                    <td>
                      @if (isOnline(u)) {
                        <span class="status status--on"><i></i>Online</span>
                      } @else if (u.lastActivityAt) {
                        <span class="status"><i></i>Seen {{ relative(u.lastActivityAt) }}</span>
                      } @else {
                        <span class="status"><i></i>Never active</span>
                      }
                    </td>
                    <td>{{ u.lastLoginAt ? (u.lastLoginAt | date: 'd MMM, h:mm a') : '—' }}</td>
                    <td class="num">{{ tradesFor(u.userId) }}</td>
                  </tr>
                } @empty {
                  <tr><td colspan="5" class="empty">No users found.</td></tr>
                }
              </tbody>
            </table>
          </div>
        </div>

        <p class="foot">Refreshes automatically every 30 seconds. Only Admin accounts can open this page or its data.</p>
      }
    </section>
  `,
  styles: `
    :host {
      display: block;
    }
    .admin {
      --bg: #070b14;
      --panel: rgba(17, 24, 39, 0.72);
      --line: rgba(148, 163, 184, 0.14);
      --text: #e7ecf5;
      --muted: #8b97ad;
      position: relative;
      min-height: 100vh;
      padding: 2rem clamp(1rem, 3vw, 2.75rem) 2.5rem;
      background: var(--bg);
      color: var(--text);
      font-family: Inter, 'Segoe UI', system-ui, sans-serif;
      overflow: hidden;
    }
    .glow {
      position: absolute;
      width: 46rem;
      height: 46rem;
      border-radius: 50%;
      filter: blur(120px);
      opacity: 0.22;
      pointer-events: none;
    }
    .glow--a {
      top: -22rem;
      left: -12rem;
      background: #4f6bff;
    }
    .glow--b {
      top: -18rem;
      right: -16rem;
      background: #d946ef;
      opacity: 0.16;
    }
    .admin > *:not(.glow) {
      position: relative;
    }
    svg {
      width: 18px;
      height: 18px;
      fill: none;
      stroke: currentColor;
      stroke-width: 2;
      stroke-linecap: round;
      stroke-linejoin: round;
    }

    .hero {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      gap: 1.25rem;
      margin-bottom: 1.5rem;
    }
    .hero-brand {
      display: flex;
      gap: 1rem;
      align-items: center;
    }
    .hero-mark {
      display: grid;
      place-items: center;
      width: 52px;
      height: 52px;
      border-radius: 16px;
      background: linear-gradient(135deg, #4f6bff, #d946ef);
      box-shadow: 0 10px 30px rgba(99, 102, 241, 0.35);
      color: #fff;
    }
    .hero-mark svg {
      width: 26px;
      height: 26px;
    }
    .eyebrow {
      margin: 0 0 0.2rem;
      font-size: 0.72rem;
      font-weight: 600;
      letter-spacing: 0.12em;
      text-transform: uppercase;
      color: #a5b4fc;
    }
    h1 {
      margin: 0;
      font-size: clamp(1.5rem, 2.4vw, 2rem);
      font-weight: 750;
      letter-spacing: -0.02em;
      background: linear-gradient(90deg, #fff 30%, #c4b5fd);
      -webkit-background-clip: text;
      background-clip: text;
      color: transparent;
    }
    .hero-sub {
      margin: 0.25rem 0 0;
      color: var(--muted);
      font-size: 0.92rem;
    }
    .hero-side {
      display: flex;
      flex-direction: column;
      align-items: flex-end;
      gap: 0.75rem;
    }
    .hero-meta {
      display: flex;
      align-items: center;
      gap: 0.6rem;
      color: var(--muted);
      font-size: 0.82rem;
    }
    .hero-nav {
      display: flex;
      flex-wrap: wrap;
      justify-content: flex-end;
      gap: 0.5rem;
    }
    .live-dot {
      width: 8px;
      height: 8px;
      border-radius: 50%;
      background: #22c55e;
      box-shadow: 0 0 0 4px rgba(34, 197, 94, 0.18);
    }
    .live-dot--busy {
      background: #f59e0b;
      box-shadow: 0 0 0 4px rgba(245, 158, 11, 0.18);
    }

    .btn {
      display: inline-flex;
      align-items: center;
      gap: 0.4rem;
      padding: 0.5rem 0.9rem;
      border-radius: 10px;
      border: 1px solid var(--line);
      background: rgba(30, 41, 59, 0.55);
      color: #dbe4f3;
      font: inherit;
      font-size: 0.84rem;
      font-weight: 550;
      text-decoration: none;
      cursor: pointer;
      transition: background 0.15s, border-color 0.15s, transform 0.15s;
    }
    .btn:hover:not(:disabled) {
      background: rgba(51, 65, 85, 0.7);
      border-color: rgba(165, 180, 252, 0.4);
      transform: translateY(-1px);
    }
    .btn:disabled {
      opacity: 0.6;
      cursor: default;
    }
    .btn--ghost {
      padding: 0.35rem 0.7rem;
      background: transparent;
    }
    .btn--primary {
      border: 0;
      background: linear-gradient(135deg, #4f6bff, #8b5cf6);
      color: #fff;
      box-shadow: 0 6px 18px rgba(99, 102, 241, 0.35);
    }
    .btn--danger {
      color: #fca5a5;
      border-color: rgba(248, 113, 113, 0.3);
    }
    .btn--danger:hover:not(:disabled) {
      background: rgba(127, 29, 29, 0.35);
      border-color: rgba(248, 113, 113, 0.55);
    }
    .spin {
      animation: spin 0.9s linear infinite;
    }

    .broker {
      display: flex;
      align-items: center;
      gap: 1rem;
      padding: 1rem 1.25rem;
      margin-bottom: 1.25rem;
      border-radius: 16px;
      border: 1px solid rgba(248, 113, 113, 0.3);
      background: linear-gradient(90deg, rgba(127, 29, 29, 0.35), rgba(17, 24, 39, 0.6));
    }
    .broker--ok {
      border-color: rgba(34, 197, 94, 0.3);
      background: linear-gradient(90deg, rgba(20, 83, 45, 0.4), rgba(17, 24, 39, 0.6));
    }
    .broker-icon {
      display: grid;
      place-items: center;
      width: 42px;
      height: 42px;
      flex: none;
      border-radius: 12px;
      background: rgba(248, 113, 113, 0.15);
      color: #f87171;
    }
    .broker--ok .broker-icon {
      background: rgba(34, 197, 94, 0.15);
      color: #4ade80;
    }
    .broker-text {
      display: flex;
      flex-direction: column;
      gap: 0.15rem;
      flex: 1;
    }
    .broker-text span {
      color: var(--muted);
      font-size: 0.86rem;
    }

    .kpis {
      display: grid;
      grid-template-columns: repeat(auto-fit, minmax(190px, 1fr));
      gap: 1rem;
      margin-bottom: 1.25rem;
    }
    .kpi {
      --accent: #818cf8;
      position: relative;
      display: flex;
      flex-direction: column;
      gap: 0.35rem;
      padding: 1.1rem 1.2rem;
      border-radius: 16px;
      border: 1px solid var(--line);
      background: var(--panel);
      backdrop-filter: blur(12px);
      overflow: hidden;
      transition: transform 0.2s, border-color 0.2s;
    }
    .kpi::before {
      content: '';
      position: absolute;
      inset: 0 0 auto;
      height: 3px;
      background: var(--accent);
      opacity: 0.85;
    }
    .kpi:hover {
      transform: translateY(-2px);
      border-color: color-mix(in srgb, var(--accent) 45%, transparent);
    }
    .kpi--violet { --accent: #a78bfa; }
    .kpi--blue { --accent: #60a5fa; }
    .kpi--green { --accent: #34d399; }
    .kpi--amber { --accent: #fbbf24; }
    .kpi--pink { --accent: #f472b6; }
    .kpi--cyan { --accent: #22d3ee; }
    .kpi-head {
      display: flex;
      justify-content: space-between;
      align-items: center;
      color: var(--muted);
      font-size: 0.8rem;
      font-weight: 550;
    }
    .kpi-head svg {
      color: var(--accent);
    }
    .kpi strong {
      font-size: 2rem;
      font-weight: 750;
      letter-spacing: -0.02em;
      line-height: 1.1;
    }
    .kpi small {
      color: var(--muted);
      font-size: 0.76rem;
    }
    .bar {
      height: 5px;
      border-radius: 99px;
      background: rgba(148, 163, 184, 0.15);
      overflow: hidden;
    }
    .bar i {
      display: block;
      height: 100%;
      border-radius: inherit;
      background: var(--accent);
      transition: width 0.5s ease;
    }
    .pulse {
      width: 9px;
      height: 9px;
      border-radius: 50%;
      background: var(--accent);
      animation: pulse 1.8s ease-out infinite;
    }
    .kpi--skeleton {
      min-height: 112px;
    }
    .kpi--skeleton span,
    .kpi--skeleton strong {
      display: block;
      border-radius: 6px;
      background: linear-gradient(90deg, rgba(148, 163, 184, 0.08), rgba(148, 163, 184, 0.2), rgba(148, 163, 184, 0.08));
      background-size: 200% 100%;
      animation: shimmer 1.3s linear infinite;
    }
    .kpi--skeleton span {
      width: 55%;
      height: 12px;
    }
    .kpi--skeleton strong {
      width: 35%;
      height: 30px;
      margin-top: 0.5rem;
    }

    .split {
      display: grid;
      grid-template-columns: minmax(0, 1.35fr) minmax(0, 1fr);
      gap: 1rem;
      margin-bottom: 1rem;
    }
    .panel {
      padding: 1.1rem 1.25rem;
      border-radius: 16px;
      border: 1px solid var(--line);
      background: var(--panel);
      backdrop-filter: blur(12px);
    }
    .split + .panel,
    .panel + .foot {
      margin-top: 0;
    }
    .panel-head {
      display: flex;
      justify-content: space-between;
      align-items: center;
      margin-bottom: 0.85rem;
    }
    h2 {
      margin: 0;
      font-size: 1.02rem;
      font-weight: 650;
    }
    .chip {
      padding: 0.2rem 0.6rem;
      border-radius: 99px;
      background: rgba(129, 140, 248, 0.12);
      color: #c7d2fe;
      font-size: 0.72rem;
      font-weight: 550;
    }
    .state {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 1rem;
      color: #fca5a5;
    }
    .empty {
      margin: 0.5rem 0;
      color: var(--muted);
      font-size: 0.88rem;
      text-align: center;
    }

    .leaders,
    .timeline {
      list-style: none;
      margin: 0;
      padding: 0;
      display: flex;
      flex-direction: column;
      gap: 0.4rem;
    }
    .leaders li,
    .timeline li {
      display: flex;
      align-items: center;
      gap: 0.75rem;
      padding: 0.6rem 0.7rem;
      border-radius: 12px;
      transition: background 0.15s;
    }
    .leaders li:hover,
    .timeline li:hover {
      background: rgba(148, 163, 184, 0.07);
    }
    .rank {
      display: grid;
      place-items: center;
      width: 26px;
      height: 26px;
      flex: none;
      border-radius: 8px;
      background: rgba(148, 163, 184, 0.12);
      color: var(--muted);
      font-size: 0.78rem;
      font-weight: 700;
    }
    .rank--1 { background: linear-gradient(135deg, #fbbf24, #f59e0b); color: #1f1300; }
    .rank--2 { background: linear-gradient(135deg, #e2e8f0, #94a3b8); color: #0f172a; }
    .rank--3 { background: linear-gradient(135deg, #fdba74, #c2410c); color: #1c0a00; }
    .avatar {
      display: grid;
      place-items: center;
      width: 38px;
      height: 38px;
      flex: none;
      border-radius: 50%;
      color: #fff;
      font-size: 0.8rem;
      font-weight: 700;
      letter-spacing: 0.02em;
    }
    .avatar--sm {
      width: 32px;
      height: 32px;
      font-size: 0.72rem;
    }
    .who {
      display: flex;
      flex-direction: column;
      min-width: 0;
      flex: 1;
    }
    .who strong {
      font-size: 0.9rem;
      font-weight: 600;
    }
    .who small {
      color: var(--muted);
      font-size: 0.76rem;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
    .trades {
      color: #cbd5e1;
      font-size: 0.86rem;
      font-weight: 600;
      white-space: nowrap;
    }
    .trades small {
      color: var(--muted);
      font-weight: 400;
    }
    .pnl {
      min-width: 92px;
      text-align: right;
      font-variant-numeric: tabular-nums;
      font-weight: 650;
      color: #cbd5e1;
    }
    .pnl--up { color: #4ade80; }
    .pnl--down { color: #f87171; }
    .when {
      color: var(--muted);
      font-size: 0.78rem;
      white-space: nowrap;
    }

    .table-wrap {
      overflow-x: auto;
    }
    table {
      width: 100%;
      border-collapse: collapse;
      font-size: 0.88rem;
    }
    th {
      padding: 0.55rem 0.75rem;
      color: var(--muted);
      font-size: 0.7rem;
      font-weight: 650;
      letter-spacing: 0.08em;
      text-align: left;
      text-transform: uppercase;
      border-bottom: 1px solid var(--line);
    }
    td {
      padding: 0.7rem 0.75rem;
      border-bottom: 1px solid rgba(148, 163, 184, 0.07);
      white-space: nowrap;
    }
    tbody tr {
      transition: background 0.15s;
    }
    tbody tr:hover {
      background: rgba(148, 163, 184, 0.06);
    }
    tbody tr:last-child td {
      border-bottom: 0;
    }
    .num {
      text-align: right;
      font-variant-numeric: tabular-nums;
    }
    .user-cell {
      display: flex;
      align-items: center;
      gap: 0.7rem;
    }
    .role {
      padding: 0.2rem 0.6rem;
      border-radius: 99px;
      background: rgba(56, 189, 248, 0.12);
      color: #7dd3fc;
      font-size: 0.74rem;
      font-weight: 650;
    }
    .role--admin {
      background: rgba(217, 70, 239, 0.15);
      color: #f0abfc;
    }
    .status {
      display: inline-flex;
      align-items: center;
      gap: 0.45rem;
      color: var(--muted);
      font-size: 0.82rem;
    }
    .status i {
      width: 7px;
      height: 7px;
      border-radius: 50%;
      background: #64748b;
    }
    .status--on {
      color: #4ade80;
    }
    .status--on i {
      background: #22c55e;
      box-shadow: 0 0 0 3px rgba(34, 197, 94, 0.2);
    }
    .foot {
      margin: 1rem 0 0;
      color: #64748b;
      font-size: 0.78rem;
      text-align: center;
    }

    @keyframes spin {
      to { transform: rotate(360deg); }
    }
    @keyframes pulse {
      0% { box-shadow: 0 0 0 0 rgba(52, 211, 153, 0.55); }
      100% { box-shadow: 0 0 0 10px rgba(52, 211, 153, 0); }
    }
    @keyframes shimmer {
      to { background-position: -200% 0; }
    }
    @media (max-width: 900px) {
      .split {
        grid-template-columns: 1fr;
      }
      .hero-side {
        align-items: flex-start;
      }
      .hero-nav {
        justify-content: flex-start;
      }
      .broker {
        flex-wrap: wrap;
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AdminDashboardComponent implements OnInit, OnDestroy {
  private readonly board = inject(BoardService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly cdr = inject(ChangeDetectorRef);
  private refreshTimer: ReturnType<typeof setInterval> | null = null;

  readonly skeleton = [1, 2, 3, 4, 5, 6];
  dash: AdminPlatformDashboard | null = null;
  users: AdminUserActivityRow[] = [];
  logins: AdminLoginHistoryEntry[] = [];
  adminCount = 0;
  loading = false;
  error = '';

  ngOnInit(): void {
    this.refresh();
    this.refreshTimer = setInterval(() => this.refresh(), REFRESH_MS);
  }

  ngOnDestroy(): void {
    if (this.refreshTimer) {
      clearInterval(this.refreshTimer);
    }
  }

  refresh(): void {
    if (this.loading) {
      return;
    }
    this.loading = true;
    this.cdr.markForCheck();
    forkJoin({
      dash: this.board.adminDashboard().pipe(
        catchError((err) => {
          this.error = err?.status === 403 ? 'Admin access required.' : 'Please try again.';
          return of(null);
        }),
      ),
      users: this.board.adminUserActivity().pipe(catchError(() => of(null))),
      logins: this.board.adminLoginHistory(8).pipe(catchError(() => of(null))),
    }).subscribe(({ dash, users, logins }) => {
      if (dash) {
        this.dash = dash;
        this.error = '';
      }
      if (users) {
        this.users = [...users].sort(
          (a, b) => Number(b.role === 'Admin') - Number(a.role === 'Admin') || a.displayName.localeCompare(b.displayName),
        );
        this.adminCount = users.filter((u) => u.role === 'Admin').length;
      }
      if (logins) {
        this.logins = logins;
      }
      this.loading = false;
      this.cdr.markForCheck();
    });
  }

  logout(): void {
    this.auth.logout().subscribe(() => void this.router.navigateByUrl('/login'));
  }

  pct(part: number, whole: number): number {
    return whole > 0 ? Math.min(100, (part / whole) * 100) : 0;
  }

  isOnline(u: AdminUserActivityRow): boolean {
    return !!u.lastActivityAt && Date.now() - Date.parse(u.lastActivityAt) < ONLINE_WINDOW_MS;
  }

  tradesFor(userId: string): number {
    return this.dash?.topUsers.find((t) => t.userId === userId)?.tradeCount ?? 0;
  }

  nameFor(entry: AdminLoginHistoryEntry): string {
    return this.users.find((u) => u.userId === entry.userId)?.displayName ?? entry.email.split('@')[0];
  }

  initials(name: string): string {
    const parts = name.trim().split(/\s+/).filter(Boolean);
    const letters = parts.length > 1 ? parts[0][0] + parts[parts.length - 1][0] : (parts[0] ?? '?').slice(0, 2);
    return letters.toUpperCase();
  }

  avatarColor(seed: string): string {
    let hash = 0;
    for (const ch of seed) {
      hash = (hash * 31 + ch.charCodeAt(0)) | 0;
    }
    const hue = Math.abs(hash) % 360;
    return `linear-gradient(135deg, hsl(${hue} 70% 55%), hsl(${(hue + 40) % 360} 70% 45%))`;
  }

  relative(iso: string): string {
    const diff = Date.now() - Date.parse(iso);
    if (!Number.isFinite(diff)) {
      return '';
    }
    const min = Math.round(diff / 60_000);
    if (min < 1) return 'just now';
    if (min < 60) return `${min}m ago`;
    const hours = Math.round(min / 60);
    if (hours < 24) return `${hours}h ago`;
    const days = Math.round(hours / 24);
    return days === 1 ? 'yesterday' : `${days}d ago`;
  }
}
