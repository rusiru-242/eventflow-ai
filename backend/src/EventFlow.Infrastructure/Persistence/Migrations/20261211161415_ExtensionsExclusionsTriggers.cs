using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EventFlow.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Database objects the EF model cannot express (docs/DATABASE_DESIGN.md §4): the btree_gist extension,
    /// exclusion constraints, the GiST allocation index, the block-vs-reservation guard trigger (EF001/EF002),
    /// append-only guards (EF003) and the ai_proposals immutability guard (EF004).
    /// </summary>
    /// <remarks>
    /// The venue guard relies on READ COMMITTED isolation: after the advisory lock is taken, each statement in the
    /// trigger takes a fresh snapshot and sees rows a concurrent transaction has just committed. Writes to
    /// venue_reservations / venue_blocks must not run under REPEATABLE READ or SERIALIZABLE.
    /// </remarks>
    public partial class ExtensionsExclusionsTriggers : Migration
    {
        /// <summary>Tables guarded by <c>fn_reject_modification</c>: audit_logs plus the Q12 tables.</summary>
        internal static readonly string[] AppendOnlyTables =
        [
            "audit_logs",
            "approval_decisions",
            "event_status_history",
            "check_ins",
            "resource_movements",
            "ai_tool_calls",
            "ai_validation_results",
            "ai_proposal_items",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // §4.1 Extension, exclusion constraints and the allocation GiST index.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");

            migrationBuilder.Sql("""
                ALTER TABLE venue_reservations
                  ADD CONSTRAINT ex_venue_reservations_no_overlap
                  EXCLUDE USING gist (venue_id WITH =, during WITH &&)
                  WHERE (status IN ('Held', 'Confirmed'));
                """);

            migrationBuilder.Sql("""
                ALTER TABLE venue_blocks
                  ADD CONSTRAINT ex_venue_blocks_no_overlap
                  EXCLUDE USING gist (venue_id WITH =, during WITH &&);
                """);

            migrationBuilder.Sql("""
                CREATE INDEX ix_resource_allocations_equipment_id_during
                  ON resource_allocations USING gist (equipment_id, during);
                """);

            // §4.2 Block-vs-reservation guard (EF001 / EF002), serialised per venue by an advisory xact lock.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION fn_venue_block_reservation_guard()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                  -- Serialise all block/reservation writes for this venue until the transaction ends.
                  PERFORM pg_advisory_xact_lock(hashtextextended('eventflow:venue:' || NEW.venue_id::text, 0));

                  IF TG_TABLE_NAME = 'venue_reservations' THEN
                    IF NEW.status IN ('Held', 'Confirmed') AND EXISTS (
                         SELECT 1 FROM venue_blocks b
                          WHERE b.venue_id = NEW.venue_id
                            AND b.during && NEW.during) THEN
                      RAISE EXCEPTION 'Venue % is blocked during the requested period %', NEW.venue_id, NEW.during
                        USING ERRCODE    = 'EF001',
                              CONSTRAINT = 'tg_venue_reservations_block_overlap',
                              HINT       = 'venue_reservation_overlaps_block';
                    END IF;

                  ELSIF TG_TABLE_NAME = 'venue_blocks' THEN
                    IF EXISTS (
                         SELECT 1 FROM venue_reservations r
                          WHERE r.venue_id = NEW.venue_id
                            AND r.status IN ('Held', 'Confirmed')
                            AND r.during && NEW.during) THEN
                      RAISE EXCEPTION 'Venue % has an active reservation overlapping block period %', NEW.venue_id, NEW.during
                        USING ERRCODE    = 'EF002',
                              CONSTRAINT = 'tg_venue_blocks_reservation_overlap',
                              HINT       = 'venue_block_overlaps_reservation';
                    END IF;
                  END IF;

                  RETURN NEW;
                END;
                $$;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER tg_venue_reservations_block_overlap
                  BEFORE INSERT OR UPDATE OF venue_id, during, status ON venue_reservations
                  FOR EACH ROW EXECUTE FUNCTION fn_venue_block_reservation_guard();
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER tg_venue_blocks_reservation_overlap
                  BEFORE INSERT OR UPDATE OF venue_id, during ON venue_blocks
                  FOR EACH ROW EXECUTE FUNCTION fn_venue_block_reservation_guard();
                """);

            // §4.3 Append-only guard (EF003) for audit_logs and the Q12 tables.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION fn_reject_modification()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                  RAISE EXCEPTION '% is append-only', TG_TABLE_NAME
                    USING ERRCODE = 'EF003', HINT = 'append_only_table';
                END;
                $$;
                """);

            foreach (var table in AppendOnlyTables)
            {
                migrationBuilder.Sql($"""
                    CREATE TRIGGER tg_{table}_append_only
                      BEFORE UPDATE OR DELETE ON {table}
                      FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();
                    """);

                migrationBuilder.Sql($"""
                    CREATE TRIGGER tg_{table}_no_truncate
                      BEFORE TRUNCATE ON {table}
                      FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
                    """);
            }

            // §4.4 ai_proposals immutability guard (EF004): only status/execution fields may change.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION fn_ai_proposals_immutable()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                  IF TG_OP = 'DELETE' THEN
                    RAISE EXCEPTION 'ai_proposals rows cannot be deleted'
                      USING ERRCODE = 'EF004', HINT = 'ai_proposal_immutable';
                  END IF;

                  IF (NEW.id, NEW.workflow_id, NEW.event_id, NEW.version, NEW.schema_version, NEW.payload,
                      NEW.created_at, NEW.created_by)
                     IS DISTINCT FROM
                     (OLD.id, OLD.workflow_id, OLD.event_id, OLD.version, OLD.schema_version, OLD.payload,
                      OLD.created_at, OLD.created_by) THEN
                    RAISE EXCEPTION 'ai_proposals % is immutable; only status/execution fields may change', OLD.id
                      USING ERRCODE = 'EF004', HINT = 'ai_proposal_immutable';
                  END IF;

                  RETURN NEW;
                END;
                $$;
                """);

            migrationBuilder.Sql("""
                CREATE TRIGGER tg_ai_proposals_immutable
                  BEFORE UPDATE OR DELETE ON ai_proposals
                  FOR EACH ROW EXECUTE FUNCTION fn_ai_proposals_immutable();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS tg_ai_proposals_immutable ON ai_proposals;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS fn_ai_proposals_immutable();");

            foreach (var table in AppendOnlyTables)
            {
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS tg_{table}_no_truncate ON {table};");
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS tg_{table}_append_only ON {table};");
            }

            migrationBuilder.Sql("DROP FUNCTION IF EXISTS fn_reject_modification();");

            migrationBuilder.Sql("DROP TRIGGER IF EXISTS tg_venue_blocks_reservation_overlap ON venue_blocks;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS tg_venue_reservations_block_overlap ON venue_reservations;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS fn_venue_block_reservation_guard();");

            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_resource_allocations_equipment_id_during;");
            migrationBuilder.Sql("ALTER TABLE venue_blocks DROP CONSTRAINT IF EXISTS ex_venue_blocks_no_overlap;");
            migrationBuilder.Sql("ALTER TABLE venue_reservations DROP CONSTRAINT IF EXISTS ex_venue_reservations_no_overlap;");

            // Created by this migration's Up(); nothing else in the schema depends on it once the objects above are gone.
            migrationBuilder.Sql("DROP EXTENSION IF EXISTS btree_gist;");
        }
    }
}
