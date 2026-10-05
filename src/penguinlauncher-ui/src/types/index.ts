export type Platform = 'Steam' | 'Riot' | 'Epic' | 'EA' | 'LinuxNative';
export type InstallationFilter = 'all' | 'installed' | 'uninstalled';
export type InstallationStatus = 'Installed' | 'NotInstalled' | 'Unknown';
export type MembershipEvidence = 'AuthenticatedLibrary' | 'LocalLibraryCache' | 'Inferred';
export interface GameMembershipInfo {
  accountId: string;
  evidence: MembershipEvidence;
  observedAt: string;
  isStale: boolean;
  canAutoSelect: boolean;
}
export interface LibraryProviderCapabilities { providerId: string; platform: Platform; supportsSync: boolean }
export type LibrarySource = 'local_only' | 'cached' | 'syncing' | 'refresh_failed' | 'disconnected' | 'provider_unavailable';
export interface LibraryAccountStatus {
  accountId: string;
  source: LibrarySource;
  canSync: boolean;
  lastAttemptAt: string | null;
  lastSuccessAt: string | null;
  failureCode: string | null;
}
export interface LibraryStatus { providers: LibraryProviderCapabilities[]; accounts: LibraryAccountStatus[]; warningCode: string | null }
export interface LibraryOperation {
  id: string;
  accountId: string;
  state: 'pending' | 'running' | 'succeeded' | 'failed' | 'cancelled';
  startedAt: string;
  finishedAt: string | null;
  failureCode: string | null;
}
export interface LibraryError { code: string; message: string }

export interface Game {
  id: string;
  name: string;
  platform: Platform;
  installPath: string;
  launchUri: string | null;
  coverImageUrl: string | null;
  backgroundImageUrl: string | null;
  associatedAccountIds: string[];
  platformGameId: string;
  isInstalled: boolean;
  installationStatus: InstallationStatus;
  memberships: GameMembershipInfo[];
  canPlay: boolean;
  canInstall: boolean;
}

export interface Account {
  id: string;
  displayName: string;
  platform: Platform;
  platformUserId: string;
  isActive: boolean;
  sessionBackupPath: string | null;
  lastLogin: string | null;
}

export interface LaunchRequest {
  gameId: string;
  accountId?: string;
}

export interface LaunchResult {
  success: boolean;
  message: string;
  accountSwapped: boolean;
}

export interface ConflictInfo {
  gameId: string;
  gameName: string;
  availableAccounts: Account[];
}

export interface PreflightResponse {
  hasConflict: boolean;
  conflict?: ConflictInfo;
}

export interface SystemInfo {
  os: string;
  isWindows: boolean;
  isLinux: boolean;
  machineName: string;
  framework: string;
  architecture: string;
}

export type ViewMode = 'grid' | 'list';
export type GridDensity = 'compact' | 'standard' | 'spacious';
export type SortOption = 'name-asc' | 'name-desc' | 'platform';
