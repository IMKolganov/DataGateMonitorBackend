-- One-off: fills "AvailabilityIncidents" with the outages from before the table existed,
-- rebuilt from the availability.check notifications. Run once after backend 1.0.3.178 has migrated:
--   psql -v ON_ERROR_STOP=1 -d <database> -f backfill-availability-incidents.sql
-- Safe to repeat: a notification inside an already stored outage is skipped.
-- No control check was made back then, so the verdict is always 'unknown'.
BEGIN;

WITH events AS (
    SELECT s."Id" AS server_id,
           s."ApiUrl" AS api_url,
           n."Id" AS notification_id,
           n."CreateDate" AS at,
           n."Type" = 'availability.check.unreachable' AS down,
           substring(n."Message" from '\(https?://[^)]+\)\. (.*)$') AS summary
    FROM xgb_dashopnvpn."Notifications" n
    CROSS JOIN LATERAL (
        -- The message names the server only by URL: take the newest one with it that already existed.
        SELECT v."Id", v."ApiUrl"
        FROM xgb_dashopnvpn."VpnServers" v
        WHERE v."ApiUrl" = substring(n."Message" from '\((https?://[^)]+)\)\.')
          AND v."CreateDate" <= n."CreateDate"
        ORDER BY v."CreateDate" DESC
        LIMIT 1
    ) s
    WHERE n."Type" IN ('availability.check.unreachable', 'availability.check.recovered')
), ordered AS (
    SELECT *, lag(down) OVER (PARTITION BY server_id ORDER BY at, notification_id) AS was_down
    FROM events
), outages AS (
    -- A repeated "unreachable" without a recovery in between is the same outage.
    SELECT o.server_id, o.api_url, o.at AS started, coalesce(o.summary, '') AS summary,
           (SELECT min(r.at) FROM events r
             WHERE r.server_id = o.server_id AND NOT r.down AND r.at > o.at) AS recovered
    FROM ordered o
    WHERE o.down AND was_down IS DISTINCT FROM TRUE
)
INSERT INTO xgb_dashopnvpn."AvailabilityIncidents"
    ("VpnServerId", "ApiUrl", "StartedAtUtc", "RecoveredAtUtc", "Cause", "Verdict", "Summary", "CreateDate", "LastUpdate")
SELECT server_id, api_url, started, recovered,
       CASE WHEN summary ILIKE '%name resolution%' OR summary ILIKE '%name or service not known%'
            THEN 'dns' ELSE 'unknown' END,
       'unknown', left(summary, 600), now(), now()
FROM outages o
WHERE NOT EXISTS (
    SELECT 1 FROM xgb_dashopnvpn."AvailabilityIncidents" i
    WHERE i."VpnServerId" = o.server_id
      AND i."StartedAtUtc" <= o.started
      AND (i."RecoveredAtUtc" IS NULL OR i."RecoveredAtUtc" >= o.started));

COMMIT;
