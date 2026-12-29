/** Log line parsing and level filtering shared by the main and admin log views. */

export type LogLevel =
  | "trace"
  | "debug"
  | "info"
  | "warn"
  | "error"
  | "critical"
  | "unknown";

export type LogLevelFilter = "all" | "debug" | "info" | "warn" | "error";

export interface ParsedLogLine {
  timestamp: string;
  level: LogLevel;
  levelLabel: string;
  message: string;
}

export const LOG_LEVEL_FILTERS: ReadonlyArray<{ value: LogLevelFilter; label: string }> = [
  { value: "all", label: "全部" },
  { value: "debug", label: "调试" },
  { value: "info", label: "信息" },
  { value: "warn", label: "警告" },
  { value: "error", label: "错误" },
];

const LEVEL_MAP: Record<string, LogLevel> = {
  TRC: "trace",
  TRACE: "trace",
  DBG: "debug",
  DEBUG: "debug",
  INF: "info",
  INFO: "info",
  WRN: "warn",
  WARN: "warn",
  WARNING: "warn",
  ERR: "error",
  ERROR: "error",
  CRT: "critical",
  CRITICAL: "critical",
};

const LINE_PATTERN =
  /^(?:(\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}(?:\.\d+)?Z?)\s+)?\[([A-Za-z]+)\]\s*(.*)$/;

export function parseLogLine(line: string): ParsedLogLine {
  const match = line.match(LINE_PATTERN);
  if (match) {
    const token = (match[2] ?? "").toUpperCase();
    const level = LEVEL_MAP[token];
    if (level) {
      return {
        timestamp: match[1] ?? "",
        level,
        levelLabel: token,
        message: match[3] ?? "",
      };
    }
  }

  // ASP.NET Core SimpleConsole fallback: "info: Category[0]" / "warn: ...".
  const consoleMatch = line.match(/^(trace|debug|info|warn|error|critical):\s+(.*)$/i);
  if (consoleMatch) {
    const token = (consoleMatch[1] ?? "info").toLowerCase();
    const level = LEVEL_MAP[token.toUpperCase()] ?? "info";
    return {
      timestamp: "",
      level,
      levelLabel: token.toUpperCase(),
      message: consoleMatch[2] ?? "",
    };
  }

  return { timestamp: "", level: "unknown", levelLabel: "", message: line };
}

export function logLevelWeight(level: LogLevel): number {
  switch (level) {
    case "trace":
      return 0;
    case "debug":
      return 1;
    case "info":
      return 2;
    case "warn":
      return 3;
    case "error":
      return 4;
    case "critical":
      return 5;
    default:
      return 2;
  }
}

export function matchesLogLevelFilter(level: LogLevel, filter: LogLevelFilter): boolean {
  if (filter === "all") {
    return true;
  }
  const threshold: Record<Exclude<LogLevelFilter, "all">, number> = {
    debug: 1,
    info: 2,
    warn: 3,
    error: 4,
  };
  return logLevelWeight(level) >= threshold[filter];
}
