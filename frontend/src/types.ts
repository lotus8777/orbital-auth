export type RegistrationMode = 'open' | 'invite' | 'closed';

export interface AuthConfig {
  site_title: string;
  site_subtitle: string;
  registration_mode: RegistrationMode;
  require_email_verify?: boolean;
  email_enabled?: boolean;
}

export interface AuthUser {
  id: number;
  username: string;
  email: string;
  display_name: string;
  role: 'admin' | 'user';
  status: 'active' | 'disabled';
  email_verified?: boolean;
  created_at: number;
  last_login_at: number;
}

export interface InviteCode {
  code: string;
  created_by: string;
  max_uses: number;
  uses: number;
  expires_at: number;
  note: string;
  created_at: number;
}

export interface OAuthClient {
  client_id: string;
  client_secret?: string;
  name: string;
  redirect_uris: string;
  created_at: number;
}

export interface AuditLog {
  id: number;
  ts: number;
  actor: string;
  action: string;
  detail: string;
  ip: string;
}

export interface AdminOverview {
  config: AuthConfig;
  users: AuthUser[];
  invites: InviteCode[];
  clients: OAuthClient[];
  audit_logs: AuditLog[];
}
