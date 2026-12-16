using Microsoft.EntityFrameworkCore.Migrations;

using ArquitecturaBase.Infrastructure.Persistence.Extensions;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDispatchOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql($"""
                CREATE SCHEMA dispatch;
                CREATE TABLE dispatch.installation (
                    singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
                    enabled boolean NOT NULL DEFAULT true,
                    origin uuid NOT NULL UNIQUE
                );
                CREATE TABLE dispatch.events (
                    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
                    origin uuid NOT NULL REFERENCES dispatch.installation(origin),
                    queue text NOT NULL,
                    payload jsonb NOT NULL,
                    due_at timestamptz NOT NULL,
                    attempt integer NOT NULL DEFAULT 0,
                    rebuildable boolean NOT NULL DEFAULT false CHECK (NOT rebuildable OR queue = 'scheduled-jobs-changed'),
                    sequence bigint GENERATED ALWAYS AS IDENTITY,
                    published_at timestamptz,
                    owner_id uuid,
                    owner_session bigint,
                    completed_at timestamptz,
                    failure text
                );
                CREATE INDEX dispatch_unpublished ON dispatch.events (sequence) WHERE published_at IS NULL;
                CREATE INDEX dispatch_open ON dispatch.events (due_at) WHERE completed_at IS NULL;
                CREATE INDEX dispatch_receipts ON dispatch.events (completed_at) WHERE failure IS NULL;
                CREATE INDEX dispatch_failed ON dispatch.events (completed_at) WHERE failure IS NOT NULL;
                CREATE TABLE dispatch.quarantine (
                    id uuid PRIMARY KEY,
                    queue text NOT NULL,
                    received_at timestamptz NOT NULL DEFAULT clock_timestamp()
                );
                CREATE FUNCTION dispatch.reject(event_id uuid, destination text) RETURNS void LANGUAGE sql AS $$
                    INSERT INTO dispatch.quarantine(id,queue) VALUES(event_id,destination) ON CONFLICT DO NOTHING;
                    SELECT pg_notify('dispatch_failure', '');
                $$;
                CREATE FUNCTION dispatch.block_legacy() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF EXISTS (SELECT FROM dispatch.installation WHERE enabled) THEN
                        RAISE EXCEPTION 'Wolverine is inactive on this installation';
                    END IF;
                    RETURN NEW;
                END $$;
                CREATE FUNCTION dispatch.bind(source_id uuid) RETURNS boolean LANGUAGE plpgsql AS $$
                DECLARE legacy regclass;
                BEGIN
                    LOCK TABLE dispatch.installation IN SHARE ROW EXCLUSIVE MODE;
                    IF EXISTS (SELECT FROM dispatch.installation WHERE origin <> source_id) THEN RETURN false; END IF;
                    IF EXISTS (SELECT FROM dispatch.installation WHERE enabled) THEN RETURN true; END IF;
                    FOREACH legacy IN ARRAY ARRAY[to_regclass('wolverine.wolverine_incoming_envelopes'),
                                                  to_regclass('wolverine.wolverine_outgoing_envelopes')]
                    LOOP
                        IF legacy IS NOT NULL THEN
                            EXECUTE format('LOCK TABLE %s IN SHARE ROW EXCLUSIVE MODE', legacy);
                        END IF;
                    END LOOP;
                    IF to_regclass('wolverine.wolverine_incoming_envelopes') IS NOT NULL THEN
                        IF EXISTS (SELECT FROM wolverine.wolverine_incoming_envelopes WHERE status IS DISTINCT FROM 'Handled') THEN
                            RETURN false;
                        END IF;
                    END IF;
                    IF to_regclass('wolverine.wolverine_outgoing_envelopes') IS NOT NULL THEN
                        IF EXISTS (SELECT FROM wolverine.wolverine_outgoing_envelopes) THEN RETURN false; END IF;
                    END IF;
                    IF to_regclass('wolverine.wolverine_dead_letters') IS NOT NULL THEN
                        IF EXISTS (SELECT FROM wolverine.wolverine_dead_letters) THEN RETURN false; END IF;
                    END IF;
                    INSERT INTO dispatch.installation(origin) VALUES (source_id)
                        ON CONFLICT (origin) DO UPDATE SET enabled = true;
                    FOREACH legacy IN ARRAY ARRAY[to_regclass('wolverine.wolverine_incoming_envelopes'),
                                                  to_regclass('wolverine.wolverine_outgoing_envelopes')]
                    LOOP
                        IF legacy IS NOT NULL THEN
                            EXECUTE format('CREATE OR REPLACE TRIGGER dispatch_fence BEFORE INSERT ON %s
                                FOR EACH ROW EXECUTE FUNCTION dispatch.block_legacy()', legacy);
                        END IF;
                    END LOOP;
                    RETURN true;
                END $$;
                CREATE FUNCTION dispatch.release(source_id uuid) RETURNS boolean LANGUAGE plpgsql AS $$
                BEGIN
                    LOCK TABLE dispatch.installation IN SHARE ROW EXCLUSIVE MODE;
                    LOCK TABLE dispatch.events IN SHARE ROW EXCLUSIVE MODE;
                    IF EXISTS (SELECT FROM dispatch.events WHERE (completed_at IS NULL AND NOT rebuildable) OR failure IS NOT NULL)
                       OR EXISTS (SELECT FROM dispatch.quarantine) THEN RETURN false; END IF;
                    IF NOT EXISTS (SELECT FROM dispatch.installation WHERE origin = source_id AND enabled) THEN RETURN false; END IF;
                    UPDATE dispatch.events SET completed_at = statement_timestamp()
                    WHERE rebuildable AND completed_at IS NULL;
                    UPDATE dispatch.installation SET enabled = false WHERE origin = source_id;
                    RETURN FOUND;
                END $$;
                CREATE FUNCTION dispatch.enqueue(source_id uuid, destination text, body jsonb, due timestamptz, retries integer,
                    alarm boolean DEFAULT false)
                RETURNS uuid LANGUAGE plpgsql AS $$
                DECLARE event_id uuid;
                BEGIN
                    PERFORM 1 FROM dispatch.installation WHERE origin = source_id AND enabled FOR SHARE;
                    IF NOT FOUND THEN RAISE EXCEPTION 'Dispatch origin is not active'; END IF;
                    INSERT INTO dispatch.events(origin, queue, payload, due_at, attempt, rebuildable)
                    VALUES (source_id, destination, body, due, retries, alarm) RETURNING id INTO event_id;
                    PERFORM pg_notify('dispatch_ready', '');
                    RETURN event_id;
                END $$;
                CREATE FUNCTION dispatch.recover() RETURNS void LANGUAGE sql AS $$
                    UPDATE dispatch.events SET published_at = NULL
                    WHERE completed_at IS NULL AND published_at IS NOT NULL
                      AND (owner_session IS NULL OR {AdvisoryLockExtensions.ReceiverAvailableExpression(record: false)});
                $$;
                CREATE FUNCTION dispatch.confirm(event_id uuid) RETURNS void LANGUAGE sql AS $$
                    UPDATE dispatch.events SET published_at = clock_timestamp()
                    WHERE id = event_id AND published_at IS NULL;
                $$;
                CREATE FUNCTION dispatch.reserve(source_id uuid, destination text, event_id uuid, token uuid, session_key bigint)
                RETURNS TABLE(body text, retries integer, available timestamptz) LANGUAGE plpgsql AS $$
                DECLARE entry dispatch.events;
                BEGIN
                    SELECT * INTO entry FROM dispatch.events
                    WHERE id = event_id AND origin = source_id AND queue = destination FOR UPDATE;
                    IF NOT FOUND THEN
                        PERFORM dispatch.reject(event_id,destination);
                        RETURN QUERY SELECT NULL::text, -1, NULL::timestamptz;
                        RETURN;
                    END IF;
                    IF entry.completed_at IS NOT NULL THEN RETURN; END IF;
                    IF entry.due_at > clock_timestamp() OR
                       (entry.owner_session IS NOT NULL AND NOT {AdvisoryLockExtensions.ReceiverAvailableExpression(record: true)}) THEN
                        RETURN QUERY SELECT NULL::text, entry.attempt, greatest(entry.due_at, clock_timestamp() + interval '2 seconds');
                        RETURN;
                    END IF;
                    UPDATE dispatch.events SET owner_id = token, owner_session = session_key
                    WHERE id = event_id;
                    RETURN QUERY SELECT entry.payload::text, entry.attempt, NULL::timestamptz;
                END $$;
                CREATE FUNCTION dispatch.finish(event_id uuid, token uuid, error_type text, next_body jsonb,
                    due timestamptz, retries integer) RETURNS boolean LANGUAGE plpgsql AS $$
                DECLARE entry dispatch.events;
                BEGIN
                    UPDATE dispatch.events SET completed_at = clock_timestamp(), failure = error_type,
                        owner_session = NULL, owner_id = NULL
                    WHERE id = event_id AND owner_id = token AND completed_at IS NULL RETURNING * INTO entry;
                    IF NOT FOUND THEN RETURN false; END IF;
                    IF error_type IS NOT NULL THEN PERFORM pg_notify('dispatch_failure', ''); END IF;
                    IF next_body IS NOT NULL THEN
                        PERFORM dispatch.enqueue(entry.origin, entry.queue, next_body, due, retries);
                    END IF;
                    DELETE FROM dispatch.events WHERE id IN (
                        SELECT id FROM dispatch.events WHERE failure IS NULL AND published_at IS NOT NULL
                        AND completed_at < statement_timestamp() - interval '30 days'
                        ORDER BY completed_at LIMIT 4 FOR UPDATE SKIP LOCKED
                    );
                    RETURN true;
                END $$;
                """.ReplaceLineEndings("\n"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                LOCK TABLE dispatch.events IN ACCESS EXCLUSIVE MODE;
                DO $$
                BEGIN
                    IF EXISTS (SELECT FROM dispatch.events WHERE completed_at IS NULL OR failure IS NOT NULL)
                       OR EXISTS (SELECT FROM dispatch.quarantine) THEN
                        RAISE EXCEPTION 'Drain pending deliveries and resolve failures before rollback';
                    END IF;
                END $$;
                DROP FUNCTION dispatch.finish(uuid, uuid, text, jsonb, timestamptz, integer);
                DROP FUNCTION dispatch.reserve(uuid, text, uuid, uuid, bigint);
                DROP FUNCTION dispatch.reject(uuid, text);
                DROP TABLE dispatch.quarantine;
                DROP FUNCTION dispatch.confirm(uuid);
                DROP FUNCTION dispatch.recover();
                DROP FUNCTION dispatch.enqueue(uuid, text, jsonb, timestamptz, integer, boolean);
                DO $$
                BEGIN
                    IF to_regclass('wolverine.wolverine_incoming_envelopes') IS NOT NULL THEN
                        DROP TRIGGER IF EXISTS dispatch_fence ON wolverine.wolverine_incoming_envelopes;
                    END IF;
                    IF to_regclass('wolverine.wolverine_outgoing_envelopes') IS NOT NULL THEN
                        DROP TRIGGER IF EXISTS dispatch_fence ON wolverine.wolverine_outgoing_envelopes;
                    END IF;
                END $$;
                DROP FUNCTION dispatch.block_legacy();
                DROP FUNCTION dispatch.bind(uuid);
                DROP FUNCTION dispatch.release(uuid);
                DROP TABLE dispatch.events;
                DROP TABLE dispatch.installation;
                DROP SCHEMA dispatch;
                """.ReplaceLineEndings("\n"));
        }
    }
}
