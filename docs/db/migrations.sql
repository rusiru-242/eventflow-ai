CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    migration_id character varying(150) NOT NULL,
    product_version character varying(32) NOT NULL,
    CONSTRAINT pk___ef_migrations_history PRIMARY KEY (migration_id)
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE outbox_messages (
        id uuid NOT NULL,
        type character varying(200) NOT NULL,
        payload jsonb NOT NULL,
        occurred_at timestamp with time zone NOT NULL,
        processed_at timestamp with time zone,
        attempts integer NOT NULL DEFAULT 0,
        last_error text,
        next_attempt_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_outbox_messages PRIMARY KEY (id),
        CONSTRAINT ck_outbox_messages_attempts CHECK (attempts >= 0)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE users (
        id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        user_name character varying(256) NOT NULL,
        normalized_user_name character varying(256) NOT NULL,
        email character varying(256) NOT NULL,
        normalized_email character varying(256) NOT NULL,
        email_confirmed boolean NOT NULL DEFAULT FALSE,
        password_hash text,
        security_stamp text,
        concurrency_stamp text,
        phone_number character varying(32),
        phone_number_confirmed boolean NOT NULL DEFAULT FALSE,
        two_factor_enabled boolean NOT NULL DEFAULT FALSE,
        lockout_end timestamp with time zone,
        lockout_enabled boolean NOT NULL DEFAULT TRUE,
        access_failed_count integer NOT NULL DEFAULT 0,
        CONSTRAINT pk_users PRIMARY KEY (id),
        CONSTRAINT ck_users_access_failed_count CHECK (access_failed_count >= 0),
        CONSTRAINT fk_users_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_users_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE audit_logs (
        id uuid NOT NULL,
        occurred_at timestamp with time zone NOT NULL,
        actor_id uuid,
        actor_type character varying(32) NOT NULL,
        action character varying(100) NOT NULL,
        entity_type character varying(100) NOT NULL,
        entity_id character varying(100) NOT NULL,
        changes jsonb NOT NULL DEFAULT ('{}'::jsonb),
        ip_address inet,
        correlation_id character varying(64),
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_audit_logs PRIMARY KEY (id),
        CONSTRAINT ck_audit_logs_actor_type_enum CHECK (actor_type IN ('User', 'System', 'AIService')),
        CONSTRAINT fk_audit_logs_users_actor_id FOREIGN KEY (actor_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE budget_rules (
        id uuid NOT NULL,
        code character varying(100) NOT NULL,
        name character varying(200) NOT NULL,
        rule_type character varying(32) NOT NULL,
        parameters jsonb NOT NULL DEFAULT ('{}'::jsonb),
        severity character varying(32) NOT NULL,
        is_active boolean NOT NULL DEFAULT TRUE,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_budget_rules PRIMARY KEY (id),
        CONSTRAINT ck_budget_rules_code_format CHECK (code ~ '^[A-Z0-9_]+$'),
        CONSTRAINT ck_budget_rules_rule_type_enum CHECK (rule_type IN ('TotalWithinLimit', 'CategoryShareMax', 'ItemAmountMax', 'ContingencyMin')),
        CONSTRAINT ck_budget_rules_severity_enum CHECK (severity IN ('Warning', 'Blocking')),
        CONSTRAINT fk_budget_rules_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_budget_rules_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE contact_messages (
        id uuid NOT NULL,
        name character varying(200) NOT NULL,
        email character varying(256) NOT NULL,
        subject character varying(200) NOT NULL,
        message text NOT NULL,
        handled_at timestamp with time zone,
        handled_by uuid,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_contact_messages PRIMARY KEY (id),
        CONSTRAINT ck_contact_messages_message_length CHECK (length(message) <= 10000),
        CONSTRAINT fk_contact_messages_users_handled_by FOREIGN KEY (handled_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE device_tokens (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        token character varying(512) NOT NULL,
        platform character varying(32) NOT NULL,
        last_seen_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_device_tokens PRIMARY KEY (id),
        CONSTRAINT ck_device_tokens_platform_enum CHECK (platform IN ('Android', 'iOS', 'Web')),
        CONSTRAINT fk_device_tokens_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE equipment_categories (
        id uuid NOT NULL,
        name character varying(100) NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_equipment_categories PRIMARY KEY (id),
        CONSTRAINT fk_equipment_categories_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_equipment_categories_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE event_categories (
        id uuid NOT NULL,
        name character varying(100) NOT NULL,
        slug character varying(100) NOT NULL,
        is_active boolean NOT NULL DEFAULT TRUE,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_event_categories PRIMARY KEY (id),
        CONSTRAINT ck_event_categories_slug_format CHECK (slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'),
        CONSTRAINT fk_event_categories_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_categories_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE file_attachments (
        id uuid NOT NULL,
        owner_id uuid NOT NULL,
        entity_type character varying(100) NOT NULL,
        entity_id uuid NOT NULL,
        file_name character varying(255) NOT NULL,
        content_type character varying(127) NOT NULL,
        size_bytes bigint NOT NULL,
        storage_key character varying(500) NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_file_attachments PRIMARY KEY (id),
        CONSTRAINT ck_file_attachments_size_bytes CHECK (size_bytes > 0),
        CONSTRAINT fk_file_attachments_users_owner_id FOREIGN KEY (owner_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE idempotency_keys (
        key character varying(100) NOT NULL,
        user_id uuid NOT NULL,
        endpoint character varying(200) NOT NULL,
        request_hash bytea NOT NULL,
        response_status integer,
        response_body jsonb,
        expires_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_idempotency_keys PRIMARY KEY (key, user_id),
        CONSTRAINT fk_idempotency_keys_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE notification_preferences (
        user_id uuid NOT NULL,
        channel character varying(32) NOT NULL,
        type character varying(100) NOT NULL,
        enabled boolean NOT NULL DEFAULT TRUE,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_notification_preferences PRIMARY KEY (user_id, channel, type),
        CONSTRAINT ck_notification_preferences_channel_enum CHECK (channel IN ('InApp', 'Email', 'Push')),
        CONSTRAINT fk_notification_preferences_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE notifications (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        type character varying(100) NOT NULL,
        title character varying(200) NOT NULL,
        body text NOT NULL,
        data jsonb NOT NULL DEFAULT ('{}'::jsonb),
        read_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_notifications PRIMARY KEY (id),
        CONSTRAINT fk_notifications_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE permissions (
        id uuid NOT NULL,
        code character varying(100) NOT NULL,
        module character varying(50) NOT NULL,
        description character varying(500) NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_permissions PRIMARY KEY (id),
        CONSTRAINT ck_permissions_code_format CHECK (code ~ '^[a-z_]+\.[a-z_]+$'),
        CONSTRAINT fk_permissions_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_permissions_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE refresh_tokens (
        id uuid NOT NULL,
        user_id uuid NOT NULL,
        token_hash bytea NOT NULL,
        family_id uuid NOT NULL,
        expires_at timestamp with time zone NOT NULL,
        created_by_ip inet,
        revoked_at timestamp with time zone,
        revoke_reason character varying(100),
        replaced_by_token_id uuid,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_refresh_tokens PRIMARY KEY (id),
        CONSTRAINT ck_refresh_tokens_expiry CHECK (expires_at > created_at),
        CONSTRAINT ck_refresh_tokens_revocation CHECK ((revoked_at IS NULL) = (revoke_reason IS NULL)),
        CONSTRAINT ck_refresh_tokens_token_hash_length CHECK (octet_length(token_hash) = 32),
        CONSTRAINT fk_refresh_tokens_refresh_tokens_replaced_by_token_id FOREIGN KEY (replaced_by_token_id) REFERENCES refresh_tokens (id) ON DELETE RESTRICT,
        CONSTRAINT fk_refresh_tokens_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE roles (
        id uuid NOT NULL,
        description character varying(500),
        is_system boolean NOT NULL DEFAULT FALSE,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        name character varying(256) NOT NULL,
        normalized_name character varying(256) NOT NULL,
        concurrency_stamp text,
        CONSTRAINT pk_roles PRIMARY KEY (id),
        CONSTRAINT fk_roles_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_roles_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE system_settings (
        key character varying(100) NOT NULL,
        value jsonb NOT NULL,
        updated_by uuid,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_system_settings PRIMARY KEY (key),
        CONSTRAINT ck_system_settings_key_format CHECK (key ~ '^[a-z0-9_.]+$'),
        CONSTRAINT fk_system_settings_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE user_claims (
        id integer GENERATED BY DEFAULT AS IDENTITY,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        user_id uuid NOT NULL,
        claim_type character varying(256),
        claim_value text,
        CONSTRAINT pk_user_claims PRIMARY KEY (id),
        CONSTRAINT fk_user_claims_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE user_logins (
        login_provider character varying(128) NOT NULL,
        provider_key character varying(128) NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        provider_display_name character varying(256),
        user_id uuid NOT NULL,
        CONSTRAINT pk_user_logins PRIMARY KEY (login_provider, provider_key),
        CONSTRAINT fk_user_logins_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE user_profiles (
        user_id uuid NOT NULL,
        first_name character varying(100) NOT NULL,
        last_name character varying(100) NOT NULL,
        avatar_url character varying(2048),
        time_zone character varying(64) NOT NULL DEFAULT 'UTC',
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_user_profiles PRIMARY KEY (user_id),
        CONSTRAINT fk_user_profiles_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE user_tokens (
        user_id uuid NOT NULL,
        login_provider character varying(128) NOT NULL,
        name character varying(128) NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        value text,
        CONSTRAINT pk_user_tokens PRIMARY KEY (user_id, login_provider, name),
        CONSTRAINT fk_user_tokens_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE venue_features (
        id uuid NOT NULL,
        code character varying(50) NOT NULL,
        name character varying(100) NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_venue_features PRIMARY KEY (id),
        CONSTRAINT ck_venue_features_code_format CHECK (code ~ '^[A-Z0-9_]+$'),
        CONSTRAINT fk_venue_features_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venue_features_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE venues (
        id uuid NOT NULL,
        name character varying(200) NOT NULL,
        slug character varying(200) NOT NULL,
        description text,
        address_line1 character varying(200) NOT NULL,
        address_line2 character varying(200),
        city character varying(100) NOT NULL,
        region character varying(100),
        postal_code character varying(20),
        country char(2) NOT NULL,
        capacity integer NOT NULL,
        hourly_rate numeric(14,2) NOT NULL,
        daily_rate numeric(14,2),
        currency char(3) NOT NULL,
        time_zone character varying(64) NOT NULL,
        manager_id uuid,
        is_active boolean NOT NULL DEFAULT TRUE,
        deleted_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_venues PRIMARY KEY (id),
        CONSTRAINT ck_venues_capacity CHECK (capacity > 0),
        CONSTRAINT ck_venues_country_format CHECK (country ~ '^[A-Z]{2}$'),
        CONSTRAINT ck_venues_currency_format CHECK (currency ~ '^[A-Z]{3}$'),
        CONSTRAINT ck_venues_daily_rate CHECK (daily_rate IS NULL OR daily_rate >= 0),
        CONSTRAINT ck_venues_hourly_rate CHECK (hourly_rate >= 0),
        CONSTRAINT ck_venues_slug_format CHECK (slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'),
        CONSTRAINT fk_venues_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venues_users_manager_id FOREIGN KEY (manager_id) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venues_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE equipment (
        id uuid NOT NULL,
        category_id uuid NOT NULL,
        name character varying(200) NOT NULL,
        sku character varying(64) NOT NULL,
        description text,
        unit_of_measure character varying(20) NOT NULL DEFAULT 'unit',
        total_quantity integer NOT NULL DEFAULT 0,
        daily_rate numeric(14,2) NOT NULL DEFAULT 0.0,
        currency char(3) NOT NULL,
        is_serialized boolean NOT NULL DEFAULT FALSE,
        is_active boolean NOT NULL DEFAULT TRUE,
        deleted_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_equipment PRIMARY KEY (id),
        CONSTRAINT ck_equipment_currency_format CHECK (currency ~ '^[A-Z]{3}$'),
        CONSTRAINT ck_equipment_daily_rate CHECK (daily_rate >= 0),
        CONSTRAINT ck_equipment_total_quantity CHECK (total_quantity >= 0),
        CONSTRAINT fk_equipment_equipment_categories_category_id FOREIGN KEY (category_id) REFERENCES equipment_categories (id) ON DELETE RESTRICT,
        CONSTRAINT fk_equipment_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_equipment_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE events (
        id uuid NOT NULL,
        organizer_id uuid NOT NULL,
        category_id uuid NOT NULL,
        title character varying(200) NOT NULL,
        slug character varying(200) NOT NULL,
        description text,
        status character varying(32) NOT NULL DEFAULT 'Draft',
        starts_at timestamp with time zone,
        ends_at timestamp with time zone,
        time_zone character varying(64) NOT NULL DEFAULT 'UTC',
        expected_attendance integer NOT NULL DEFAULT 0,
        visibility character varying(32) NOT NULL DEFAULT 'Private',
        published_at timestamp with time zone,
        cancelled_at timestamp with time zone,
        cancellation_reason text,
        deleted_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_events PRIMARY KEY (id),
        CONSTRAINT ck_events_cancelled CHECK ((status = 'Cancelled') = (cancelled_at IS NOT NULL)),
        CONSTRAINT ck_events_dates CHECK ((starts_at IS NULL AND ends_at IS NULL) OR (starts_at IS NOT NULL AND ends_at IS NOT NULL AND ends_at > starts_at)),
        CONSTRAINT ck_events_dates_required CHECK (status NOT IN ('Approved', 'Scheduled', 'Published', 'Completed') OR starts_at IS NOT NULL),
        CONSTRAINT ck_events_expected_attendance CHECK (expected_attendance >= 0),
        CONSTRAINT ck_events_published CHECK (status <> 'Published' OR published_at IS NOT NULL),
        CONSTRAINT ck_events_slug_format CHECK (slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'),
        CONSTRAINT ck_events_status_enum CHECK (status IN ('Draft', 'Submitted', 'Planning', 'PlanningFailed', 'ProposalReady', 'UnderReview', 'ChangesRequested', 'Approved', 'Scheduled', 'Published', 'Completed', 'Cancelled', 'Rejected')),
        CONSTRAINT ck_events_visibility_enum CHECK (visibility IN ('Public', 'Private')),
        CONSTRAINT fk_events_event_categories_category_id FOREIGN KEY (category_id) REFERENCES event_categories (id) ON DELETE RESTRICT,
        CONSTRAINT fk_events_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_events_users_organizer_id FOREIGN KEY (organizer_id) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_events_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE approval_policies (
        id uuid NOT NULL,
        name character varying(200) NOT NULL,
        applies_to character varying(32) NOT NULL,
        condition jsonb NOT NULL DEFAULT ('{}'::jsonb),
        required_role_id uuid NOT NULL,
        min_approvals integer NOT NULL DEFAULT 1,
        sort_order integer NOT NULL DEFAULT 100,
        is_active boolean NOT NULL DEFAULT TRUE,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_approval_policies PRIMARY KEY (id),
        CONSTRAINT ck_approval_policies_applies_to_enum CHECK (applies_to IN ('Proposal', 'ManualEvent')),
        CONSTRAINT ck_approval_policies_min_approvals CHECK (min_approvals >= 1),
        CONSTRAINT fk_approval_policies_roles_required_role_id FOREIGN KEY (required_role_id) REFERENCES roles (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_policies_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_policies_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE role_claims (
        id integer GENERATED BY DEFAULT AS IDENTITY,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        role_id uuid NOT NULL,
        claim_type character varying(256),
        claim_value text,
        CONSTRAINT pk_role_claims PRIMARY KEY (id),
        CONSTRAINT fk_role_claims_roles_role_id FOREIGN KEY (role_id) REFERENCES roles (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE role_permissions (
        role_id uuid NOT NULL,
        permission_id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_role_permissions PRIMARY KEY (role_id, permission_id),
        CONSTRAINT fk_role_permissions_permissions_permission_id FOREIGN KEY (permission_id) REFERENCES permissions (id) ON DELETE CASCADE,
        CONSTRAINT fk_role_permissions_roles_role_id FOREIGN KEY (role_id) REFERENCES roles (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE user_roles (
        user_id uuid NOT NULL,
        role_id uuid NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_user_roles PRIMARY KEY (user_id, role_id),
        CONSTRAINT fk_user_roles_roles_role_id FOREIGN KEY (role_id) REFERENCES roles (id) ON DELETE CASCADE,
        CONSTRAINT fk_user_roles_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE venue_blocks (
        id uuid NOT NULL,
        venue_id uuid NOT NULL,
        during tstzrange NOT NULL,
        reason character varying(500) NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_venue_blocks PRIMARY KEY (id),
        CONSTRAINT ck_venue_blocks_during_bounded CHECK (NOT isempty(during) AND NOT lower_inf(during) AND NOT upper_inf(during) AND lower_inc(during) AND NOT upper_inc(during)),
        CONSTRAINT fk_venue_blocks_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venue_blocks_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venue_blocks_venues_venue_id FOREIGN KEY (venue_id) REFERENCES venues (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE venue_feature_links (
        venue_id uuid NOT NULL,
        feature_id uuid NOT NULL,
        notes character varying(500),
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_venue_feature_links PRIMARY KEY (venue_id, feature_id),
        CONSTRAINT fk_venue_feature_links_venue_features_feature_id FOREIGN KEY (feature_id) REFERENCES venue_features (id) ON DELETE CASCADE,
        CONSTRAINT fk_venue_feature_links_venues_venue_id FOREIGN KEY (venue_id) REFERENCES venues (id) ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE equipment_units (
        id uuid NOT NULL,
        equipment_id uuid NOT NULL,
        serial_number character varying(100) NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Available',
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_equipment_units PRIMARY KEY (id),
        CONSTRAINT ck_equipment_units_status_enum CHECK (status IN ('Available', 'InUse', 'Maintenance', 'Retired')),
        CONSTRAINT fk_equipment_units_equipment_equipment_id FOREIGN KEY (equipment_id) REFERENCES equipment (id) ON DELETE RESTRICT,
        CONSTRAINT fk_equipment_units_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_equipment_units_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE event_budgets (
        id uuid NOT NULL,
        event_id uuid NOT NULL,
        currency char(3) NOT NULL,
        total_limit numeric(14,2) NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Draft',
        locked_at timestamp with time zone,
        locked_by uuid,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_event_budgets PRIMARY KEY (id),
        CONSTRAINT ck_event_budgets_currency_format CHECK (currency ~ '^[A-Z]{3}$'),
        CONSTRAINT ck_event_budgets_locked CHECK ((status = 'Locked') = (locked_at IS NOT NULL)),
        CONSTRAINT ck_event_budgets_status_enum CHECK (status IN ('Draft', 'Locked')),
        CONSTRAINT ck_event_budgets_total_limit CHECK (total_limit >= 0),
        CONSTRAINT fk_event_budgets_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_budgets_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_budgets_users_locked_by FOREIGN KEY (locked_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_budgets_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE event_requests (
        id uuid NOT NULL,
        event_id uuid NOT NULL,
        version integer NOT NULL,
        objectives text NOT NULL,
        requirements jsonb NOT NULL DEFAULT ('{}'::jsonb),
        preferred_window tstzrange,
        expected_attendance integer NOT NULL,
        budget_limit numeric(14,2),
        currency char(3),
        submitted_by uuid NOT NULL,
        submitted_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_event_requests PRIMARY KEY (id),
        CONSTRAINT ck_event_requests_budget_currency CHECK ((budget_limit IS NULL) = (currency IS NULL)),
        CONSTRAINT ck_event_requests_budget_limit CHECK (budget_limit IS NULL OR budget_limit >= 0),
        CONSTRAINT ck_event_requests_currency_format CHECK (currency IS NULL OR currency ~ '^[A-Z]{3}$'),
        CONSTRAINT ck_event_requests_expected_attendance CHECK (expected_attendance >= 0),
        CONSTRAINT ck_event_requests_preferred_window_bounded CHECK (preferred_window IS NULL OR (NOT isempty(preferred_window) AND NOT lower_inf(preferred_window) AND NOT upper_inf(preferred_window) AND lower_inc(preferred_window) AND NOT upper_inc(preferred_window))),
        CONSTRAINT ck_event_requests_version CHECK (version > 0),
        CONSTRAINT fk_event_requests_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_requests_users_submitted_by FOREIGN KEY (submitted_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE event_status_history (
        id uuid NOT NULL,
        event_id uuid NOT NULL,
        from_status character varying(32),
        to_status character varying(32) NOT NULL,
        changed_by uuid,
        reason text,
        changed_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_event_status_history PRIMARY KEY (id),
        CONSTRAINT ck_event_status_history_from_status_enum CHECK (from_status IN ('Draft', 'Submitted', 'Planning', 'PlanningFailed', 'ProposalReady', 'UnderReview', 'ChangesRequested', 'Approved', 'Scheduled', 'Published', 'Completed', 'Cancelled', 'Rejected')),
        CONSTRAINT ck_event_status_history_to_status_enum CHECK (to_status IN ('Draft', 'Submitted', 'Planning', 'PlanningFailed', 'ProposalReady', 'UnderReview', 'ChangesRequested', 'Approved', 'Scheduled', 'Published', 'Completed', 'Cancelled', 'Rejected')),
        CONSTRAINT fk_event_status_history_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_status_history_users_changed_by FOREIGN KEY (changed_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE ticket_types (
        id uuid NOT NULL,
        event_id uuid NOT NULL,
        name character varying(100) NOT NULL,
        price numeric(14,2) NOT NULL DEFAULT 0.0,
        currency char(3) NOT NULL,
        capacity integer NOT NULL,
        sold integer NOT NULL DEFAULT 0,
        sales_starts_at timestamp with time zone,
        sales_ends_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_ticket_types PRIMARY KEY (id),
        CONSTRAINT ck_ticket_types_capacity CHECK (capacity > 0),
        CONSTRAINT ck_ticket_types_currency_format CHECK (currency ~ '^[A-Z]{3}$'),
        CONSTRAINT ck_ticket_types_price CHECK (price >= 0),
        CONSTRAINT ck_ticket_types_sales_window CHECK (sales_starts_at IS NULL OR sales_ends_at IS NULL OR sales_ends_at > sales_starts_at),
        CONSTRAINT ck_ticket_types_sold CHECK (sold >= 0),
        CONSTRAINT ck_ticket_types_sold_le_capacity CHECK (sold <= capacity),
        CONSTRAINT fk_ticket_types_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ticket_types_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ticket_types_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE ai_workflows (
        id uuid NOT NULL,
        event_id uuid NOT NULL,
        event_request_id uuid NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Queued',
        started_at timestamp with time zone,
        finished_at timestamp with time zone,
        error text,
        triggered_by uuid,
        model character varying(100),
        tokens_used integer NOT NULL DEFAULT 0,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_ai_workflows PRIMARY KEY (id),
        CONSTRAINT ck_ai_workflows_finished CHECK (finished_at IS NULL OR (started_at IS NOT NULL AND finished_at >= started_at)),
        CONSTRAINT ck_ai_workflows_status_enum CHECK (status IN ('Queued', 'Running', 'Succeeded', 'Failed', 'TimedOut', 'Cancelled')),
        CONSTRAINT ck_ai_workflows_tokens_used CHECK (tokens_used >= 0),
        CONSTRAINT fk_ai_workflows_event_requests_event_request_id FOREIGN KEY (event_request_id) REFERENCES event_requests (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_workflows_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_workflows_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_workflows_users_triggered_by FOREIGN KEY (triggered_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_workflows_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE event_registrations (
        id uuid NOT NULL,
        event_id uuid NOT NULL,
        user_id uuid NOT NULL,
        ticket_type_id uuid NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Registered',
        registered_at timestamp with time zone NOT NULL,
        cancelled_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_event_registrations PRIMARY KEY (id),
        CONSTRAINT ck_event_registrations_cancelled CHECK ((status = 'Cancelled') = (cancelled_at IS NOT NULL)),
        CONSTRAINT ck_event_registrations_status_enum CHECK (status IN ('Registered', 'Cancelled')),
        CONSTRAINT fk_event_registrations_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_registrations_ticket_types_ticket_type_id FOREIGN KEY (ticket_type_id) REFERENCES ticket_types (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_registrations_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_registrations_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_event_registrations_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE waitlist (
        id uuid NOT NULL,
        event_id uuid NOT NULL,
        user_id uuid NOT NULL,
        ticket_type_id uuid NOT NULL,
        position integer NOT NULL,
        promoted_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_waitlist PRIMARY KEY (id),
        CONSTRAINT ck_waitlist_position CHECK (position > 0),
        CONSTRAINT fk_waitlist_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_waitlist_ticket_types_ticket_type_id FOREIGN KEY (ticket_type_id) REFERENCES ticket_types (id) ON DELETE RESTRICT,
        CONSTRAINT fk_waitlist_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_waitlist_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_waitlist_users_user_id FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE ai_proposals (
        id uuid NOT NULL,
        workflow_id uuid NOT NULL,
        event_id uuid NOT NULL,
        version integer NOT NULL,
        schema_version character varying(20) NOT NULL,
        payload jsonb NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Draft',
        executed_at timestamp with time zone,
        executed_by uuid,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_ai_proposals PRIMARY KEY (id),
        CONSTRAINT ck_ai_proposals_executed CHECK ((status = 'Executed') = (executed_at IS NOT NULL)),
        CONSTRAINT ck_ai_proposals_status_enum CHECK (status IN ('Draft', 'Validated', 'Invalid', 'UnderReview', 'Approved', 'Rejected', 'Superseded', 'Executed')),
        CONSTRAINT ck_ai_proposals_version CHECK (version > 0),
        CONSTRAINT fk_ai_proposals_ai_workflows_workflow_id FOREIGN KEY (workflow_id) REFERENCES ai_workflows (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_proposals_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_proposals_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_proposals_users_executed_by FOREIGN KEY (executed_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_proposals_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE ai_tool_calls (
        id uuid NOT NULL,
        workflow_id uuid NOT NULL,
        agent character varying(64) NOT NULL,
        tool_name character varying(100) NOT NULL,
        arguments jsonb NOT NULL DEFAULT ('{}'::jsonb),
        status_code integer,
        result_bytes integer,
        duration_ms integer,
        called_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_ai_tool_calls PRIMARY KEY (id),
        CONSTRAINT ck_ai_tool_calls_duration_ms CHECK (duration_ms IS NULL OR duration_ms >= 0),
        CONSTRAINT ck_ai_tool_calls_result_bytes CHECK (result_bytes IS NULL OR result_bytes >= 0),
        CONSTRAINT fk_ai_tool_calls_ai_workflows_workflow_id FOREIGN KEY (workflow_id) REFERENCES ai_workflows (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE ai_workflow_steps (
        id uuid NOT NULL,
        workflow_id uuid NOT NULL,
        step_key character varying(100) NOT NULL,
        agent character varying(64) NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Pending',
        started_at timestamp with time zone,
        finished_at timestamp with time zone,
        summary jsonb NOT NULL DEFAULT ('{}'::jsonb),
        error text,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_ai_workflow_steps PRIMARY KEY (id),
        CONSTRAINT ck_ai_workflow_steps_finished CHECK (finished_at IS NULL OR (started_at IS NOT NULL AND finished_at >= started_at)),
        CONSTRAINT ck_ai_workflow_steps_status_enum CHECK (status IN ('Pending', 'Running', 'Succeeded', 'Failed', 'Skipped')),
        CONSTRAINT fk_ai_workflow_steps_ai_workflows_workflow_id FOREIGN KEY (workflow_id) REFERENCES ai_workflows (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_workflow_steps_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_workflow_steps_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE tickets (
        id uuid NOT NULL,
        registration_id uuid NOT NULL,
        code character varying(32) NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Valid',
        issued_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_tickets PRIMARY KEY (id),
        CONSTRAINT ck_tickets_status_enum CHECK (status IN ('Valid', 'Used', 'Cancelled')),
        CONSTRAINT fk_tickets_event_registrations_registration_id FOREIGN KEY (registration_id) REFERENCES event_registrations (id) ON DELETE RESTRICT,
        CONSTRAINT fk_tickets_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_tickets_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE ai_proposal_items (
        id uuid NOT NULL,
        proposal_id uuid NOT NULL,
        item_type character varying(32) NOT NULL,
        venue_id uuid,
        equipment_id uuid,
        quantity integer,
        starts_at timestamp with time zone,
        ends_at timestamp with time zone,
        amount numeric(14,2),
        cost_category character varying(32),
        rank integer NOT NULL DEFAULT 1,
        notes text,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_ai_proposal_items PRIMARY KEY (id),
        CONSTRAINT ck_ai_proposal_items_amount CHECK (amount IS NULL OR amount >= 0),
        CONSTRAINT ck_ai_proposal_items_cost_category_enum CHECK (cost_category IN ('Venue', 'Equipment', 'Catering', 'Staffing', 'Marketing', 'Other')),
        CONSTRAINT ck_ai_proposal_items_item_type_enum CHECK (item_type IN ('Venue', 'Equipment', 'Cost')),
        CONSTRAINT ck_ai_proposal_items_quantity CHECK (quantity IS NULL OR quantity > 0),
        CONSTRAINT ck_ai_proposal_items_rank CHECK (rank > 0),
        CONSTRAINT ck_ai_proposal_items_type_shape CHECK ((item_type = 'Venue' AND venue_id IS NOT NULL AND equipment_id IS NULL AND starts_at IS NOT NULL AND ends_at IS NOT NULL AND cost_category IS NULL) OR (item_type = 'Equipment' AND equipment_id IS NOT NULL AND venue_id IS NULL AND quantity IS NOT NULL AND starts_at IS NOT NULL AND ends_at IS NOT NULL AND cost_category IS NULL) OR (item_type = 'Cost' AND venue_id IS NULL AND equipment_id IS NULL AND amount IS NOT NULL AND cost_category IS NOT NULL)),
        CONSTRAINT ck_ai_proposal_items_window CHECK (ends_at IS NULL OR starts_at IS NULL OR ends_at > starts_at),
        CONSTRAINT fk_ai_proposal_items_ai_proposals_proposal_id FOREIGN KEY (proposal_id) REFERENCES ai_proposals (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_proposal_items_equipment_equipment_id FOREIGN KEY (equipment_id) REFERENCES equipment (id) ON DELETE RESTRICT,
        CONSTRAINT fk_ai_proposal_items_venues_venue_id FOREIGN KEY (venue_id) REFERENCES venues (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE ai_validation_results (
        id uuid NOT NULL,
        proposal_id uuid NOT NULL,
        rule_code character varying(100) NOT NULL,
        severity character varying(32) NOT NULL,
        passed boolean NOT NULL,
        message character varying(1000) NOT NULL,
        details jsonb NOT NULL DEFAULT ('{}'::jsonb),
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_ai_validation_results PRIMARY KEY (id),
        CONSTRAINT ck_ai_validation_results_severity_enum CHECK (severity IN ('Info', 'Warning', 'Blocking')),
        CONSTRAINT fk_ai_validation_results_ai_proposals_proposal_id FOREIGN KEY (proposal_id) REFERENCES ai_proposals (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE approval_requests (
        id uuid NOT NULL,
        event_id uuid NOT NULL,
        proposal_id uuid,
        policy_id uuid,
        required_role_id uuid NOT NULL,
        min_approvals integer NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Pending',
        requested_by uuid NOT NULL,
        requested_at timestamp with time zone NOT NULL,
        closed_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_approval_requests PRIMARY KEY (id),
        CONSTRAINT ck_approval_requests_closed CHECK ((status = 'Pending') = (closed_at IS NULL)),
        CONSTRAINT ck_approval_requests_min_approvals CHECK (min_approvals >= 1),
        CONSTRAINT ck_approval_requests_status_enum CHECK (status IN ('Pending', 'Approved', 'Rejected', 'ChangesRequested', 'Cancelled')),
        CONSTRAINT fk_approval_requests_ai_proposals_proposal_id FOREIGN KEY (proposal_id) REFERENCES ai_proposals (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_requests_approval_policies_policy_id FOREIGN KEY (policy_id) REFERENCES approval_policies (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_requests_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_requests_roles_required_role_id FOREIGN KEY (required_role_id) REFERENCES roles (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_requests_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_requests_users_requested_by FOREIGN KEY (requested_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_requests_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE resource_allocations (
        id uuid NOT NULL,
        equipment_id uuid NOT NULL,
        event_id uuid NOT NULL,
        quantity integer NOT NULL,
        during tstzrange NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Held',
        hold_expires_at timestamp with time zone,
        proposal_id uuid,
        confirmed_by uuid,
        confirmed_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_resource_allocations PRIMARY KEY (id),
        CONSTRAINT ck_resource_allocations_confirmed CHECK (status <> 'Confirmed' OR (confirmed_at IS NOT NULL AND confirmed_by IS NOT NULL)),
        CONSTRAINT ck_resource_allocations_during_bounded CHECK (NOT isempty(during) AND NOT lower_inf(during) AND NOT upper_inf(during) AND lower_inc(during) AND NOT upper_inc(during)),
        CONSTRAINT ck_resource_allocations_hold CHECK (status <> 'Held' OR hold_expires_at IS NOT NULL),
        CONSTRAINT ck_resource_allocations_quantity CHECK (quantity > 0),
        CONSTRAINT ck_resource_allocations_status_enum CHECK (status IN ('Held', 'Confirmed', 'Released', 'Cancelled')),
        CONSTRAINT fk_resource_allocations_ai_proposals_proposal_id FOREIGN KEY (proposal_id) REFERENCES ai_proposals (id) ON DELETE RESTRICT,
        CONSTRAINT fk_resource_allocations_equipment_equipment_id FOREIGN KEY (equipment_id) REFERENCES equipment (id) ON DELETE RESTRICT,
        CONSTRAINT fk_resource_allocations_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_resource_allocations_users_confirmed_by FOREIGN KEY (confirmed_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_resource_allocations_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_resource_allocations_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE venue_reservations (
        id uuid NOT NULL,
        venue_id uuid NOT NULL,
        event_id uuid NOT NULL,
        during tstzrange NOT NULL,
        status character varying(32) NOT NULL DEFAULT 'Held',
        hold_expires_at timestamp with time zone,
        proposal_id uuid,
        price numeric(14,2) NOT NULL,
        currency char(3) NOT NULL,
        confirmed_by uuid,
        confirmed_at timestamp with time zone,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_venue_reservations PRIMARY KEY (id),
        CONSTRAINT ck_venue_reservations_confirmed CHECK (status <> 'Confirmed' OR (confirmed_at IS NOT NULL AND confirmed_by IS NOT NULL)),
        CONSTRAINT ck_venue_reservations_currency_format CHECK (currency ~ '^[A-Z]{3}$'),
        CONSTRAINT ck_venue_reservations_during_bounded CHECK (NOT isempty(during) AND NOT lower_inf(during) AND NOT upper_inf(during) AND lower_inc(during) AND NOT upper_inc(during)),
        CONSTRAINT ck_venue_reservations_hold CHECK (status <> 'Held' OR hold_expires_at IS NOT NULL),
        CONSTRAINT ck_venue_reservations_price CHECK (price >= 0),
        CONSTRAINT ck_venue_reservations_status_enum CHECK (status IN ('Held', 'Confirmed', 'Released', 'Cancelled')),
        CONSTRAINT fk_venue_reservations_ai_proposals_proposal_id FOREIGN KEY (proposal_id) REFERENCES ai_proposals (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venue_reservations_events_event_id FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venue_reservations_users_confirmed_by FOREIGN KEY (confirmed_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venue_reservations_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venue_reservations_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_venue_reservations_venues_venue_id FOREIGN KEY (venue_id) REFERENCES venues (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE check_ins (
        id uuid NOT NULL,
        ticket_id uuid NOT NULL,
        checked_in_at timestamp with time zone NOT NULL,
        checked_in_by uuid NOT NULL,
        device_info character varying(256),
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_check_ins PRIMARY KEY (id),
        CONSTRAINT fk_check_ins_tickets_ticket_id FOREIGN KEY (ticket_id) REFERENCES tickets (id) ON DELETE RESTRICT,
        CONSTRAINT fk_check_ins_users_checked_in_by FOREIGN KEY (checked_in_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE budget_items (
        id uuid NOT NULL,
        budget_id uuid NOT NULL,
        category character varying(32) NOT NULL,
        description character varying(500) NOT NULL,
        quantity numeric(12,2) NOT NULL DEFAULT 1.0,
        unit_cost numeric(14,2) NOT NULL,
        amount numeric(14,2) NOT NULL,
        source character varying(32) NOT NULL DEFAULT 'Manual',
        proposal_item_id uuid,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_budget_items PRIMARY KEY (id),
        CONSTRAINT ck_budget_items_ai_source CHECK (source <> 'AIProposal' OR proposal_item_id IS NOT NULL),
        CONSTRAINT ck_budget_items_amount CHECK (amount >= 0),
        CONSTRAINT ck_budget_items_amount_consistent CHECK (amount = round(quantity * unit_cost, 2)),
        CONSTRAINT ck_budget_items_category_enum CHECK (category IN ('Venue', 'Equipment', 'Catering', 'Staffing', 'Marketing', 'Other')),
        CONSTRAINT ck_budget_items_quantity CHECK (quantity > 0),
        CONSTRAINT ck_budget_items_source_enum CHECK (source IN ('Manual', 'AIProposal')),
        CONSTRAINT ck_budget_items_unit_cost CHECK (unit_cost >= 0),
        CONSTRAINT fk_budget_items_ai_proposal_items_proposal_item_id FOREIGN KEY (proposal_item_id) REFERENCES ai_proposal_items (id) ON DELETE RESTRICT,
        CONSTRAINT fk_budget_items_event_budgets_budget_id FOREIGN KEY (budget_id) REFERENCES event_budgets (id) ON DELETE RESTRICT,
        CONSTRAINT fk_budget_items_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_budget_items_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE approval_decisions (
        id uuid NOT NULL,
        request_id uuid NOT NULL,
        approver_id uuid NOT NULL,
        role_id uuid NOT NULL,
        decision character varying(32) NOT NULL,
        comment text,
        is_override boolean NOT NULL DEFAULT FALSE,
        decided_at timestamp with time zone NOT NULL,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_approval_decisions PRIMARY KEY (id),
        CONSTRAINT ck_approval_decisions_comment CHECK (decision = 'Approve' OR (comment IS NOT NULL AND length(btrim(comment)) > 0)),
        CONSTRAINT ck_approval_decisions_decision_enum CHECK (decision IN ('Approve', 'Reject', 'RequestChanges')),
        CONSTRAINT fk_approval_decisions_approval_requests_request_id FOREIGN KEY (request_id) REFERENCES approval_requests (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_decisions_roles_role_id FOREIGN KEY (role_id) REFERENCES roles (id) ON DELETE RESTRICT,
        CONSTRAINT fk_approval_decisions_users_approver_id FOREIGN KEY (approver_id) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE resource_movements (
        id uuid NOT NULL,
        allocation_id uuid NOT NULL,
        equipment_unit_id uuid,
        type character varying(32) NOT NULL,
        quantity integer NOT NULL,
        occurred_at timestamp with time zone NOT NULL,
        performed_by uuid NOT NULL,
        notes text,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        CONSTRAINT pk_resource_movements PRIMARY KEY (id),
        CONSTRAINT ck_resource_movements_quantity CHECK (quantity > 0),
        CONSTRAINT ck_resource_movements_type_enum CHECK (type IN ('CheckOut', 'Return', 'Damaged', 'Lost')),
        CONSTRAINT ck_resource_movements_unit_quantity CHECK (equipment_unit_id IS NULL OR quantity = 1),
        CONSTRAINT fk_resource_movements_equipment_units_equipment_unit_id FOREIGN KEY (equipment_unit_id) REFERENCES equipment_units (id) ON DELETE RESTRICT,
        CONSTRAINT fk_resource_movements_resource_allocations_allocation_id FOREIGN KEY (allocation_id) REFERENCES resource_allocations (id) ON DELETE RESTRICT,
        CONSTRAINT fk_resource_movements_users_performed_by FOREIGN KEY (performed_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE TABLE expenses (
        id uuid NOT NULL,
        budget_id uuid NOT NULL,
        budget_item_id uuid,
        amount numeric(14,2) NOT NULL,
        incurred_at timestamp with time zone NOT NULL,
        description character varying(500) NOT NULL,
        recorded_by uuid NOT NULL,
        receipt_attachment_id uuid,
        created_at timestamp with time zone NOT NULL DEFAULT (now()),
        updated_at timestamp with time zone NOT NULL DEFAULT (now()),
        created_by uuid,
        updated_by uuid,
        CONSTRAINT pk_expenses PRIMARY KEY (id),
        CONSTRAINT ck_expenses_amount CHECK (amount > 0),
        CONSTRAINT fk_expenses_budget_items_budget_item_id FOREIGN KEY (budget_item_id) REFERENCES budget_items (id) ON DELETE RESTRICT,
        CONSTRAINT fk_expenses_event_budgets_budget_id FOREIGN KEY (budget_id) REFERENCES event_budgets (id) ON DELETE RESTRICT,
        CONSTRAINT fk_expenses_file_attachments_receipt_attachment_id FOREIGN KEY (receipt_attachment_id) REFERENCES file_attachments (id) ON DELETE RESTRICT,
        CONSTRAINT fk_expenses_users_created_by FOREIGN KEY (created_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_expenses_users_recorded_by FOREIGN KEY (recorded_by) REFERENCES users (id) ON DELETE RESTRICT,
        CONSTRAINT fk_expenses_users_updated_by FOREIGN KEY (updated_by) REFERENCES users (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_proposal_items_equipment_id ON ai_proposal_items (equipment_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_proposal_items_proposal_id_item_type_rank ON ai_proposal_items (proposal_id, item_type, rank);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_proposal_items_venue_id ON ai_proposal_items (venue_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_proposals_executed_by ON ai_proposals (executed_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_proposals_workflow_id ON ai_proposals (workflow_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_ai_proposals_event_id_version ON ai_proposals (event_id, version);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_tool_calls_workflow_id_called_at ON ai_tool_calls (workflow_id, called_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_validation_results_proposal_id ON ai_validation_results (proposal_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_ai_workflow_steps_workflow_id_step_key ON ai_workflow_steps (workflow_id, step_key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_workflows_active ON ai_workflows (started_at) WHERE status IN ('Queued', 'Running');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_workflows_event_id ON ai_workflows (event_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_workflows_event_request_id ON ai_workflows (event_request_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_ai_workflows_triggered_by ON ai_workflows (triggered_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_ai_workflows_one_active_per_event ON ai_workflows (event_id) WHERE status IN ('Queued', 'Running');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_decisions_approver_id ON approval_decisions (approver_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_decisions_role_id ON approval_decisions (role_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_approval_decisions_request_id_approver_id ON approval_decisions (request_id, approver_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_policies_active ON approval_policies (applies_to, sort_order) WHERE is_active;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_policies_required_role_id ON approval_policies (required_role_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_requests_event_id ON approval_requests (event_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_requests_pending ON approval_requests (required_role_id, requested_at) WHERE status = 'Pending';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_requests_policy_id ON approval_requests (policy_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_requests_proposal_id ON approval_requests (proposal_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_requests_requested_by ON approval_requests (requested_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_approval_requests_required_role_id ON approval_requests (required_role_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_approval_requests_one_pending_per_event ON approval_requests (event_id) WHERE status = 'Pending';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_audit_logs_actor_id_occurred_at ON audit_logs (actor_id, occurred_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_audit_logs_correlation_id ON audit_logs (correlation_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_audit_logs_entity ON audit_logs (entity_type, entity_id, occurred_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_audit_logs_occurred_at ON audit_logs USING brin (occurred_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_budget_items_budget_id_category ON budget_items (budget_id, category);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_budget_items_proposal_item_id ON budget_items (proposal_item_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_budget_rules_code ON budget_rules (code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_check_ins_checked_in_by ON check_ins (checked_in_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_check_ins_ticket_id ON check_ins (ticket_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_contact_messages_handled_by ON contact_messages (handled_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_contact_messages_unhandled ON contact_messages (created_at) WHERE handled_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_device_tokens_user_id ON device_tokens (user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_device_tokens_token ON device_tokens (token);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_equipment_category_id ON equipment (category_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_equipment_sku ON equipment (sku) WHERE deleted_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_equipment_categories_name ON equipment_categories (name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_equipment_units_equipment_id_status ON equipment_units (equipment_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_equipment_units_equipment_id_serial_number ON equipment_units (equipment_id, serial_number);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_event_budgets_locked_by ON event_budgets (locked_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_event_budgets_event_id ON event_budgets (event_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_event_categories_name ON event_categories (name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_event_categories_slug ON event_categories (slug);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_event_registrations_event_id_status ON event_registrations (event_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_event_registrations_ticket_type_id ON event_registrations (ticket_type_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_event_registrations_user_id ON event_registrations (user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_event_registrations_active ON event_registrations (event_id, user_id) WHERE status = 'Registered';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_event_requests_submitted_by ON event_requests (submitted_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_event_requests_event_id_version ON event_requests (event_id, version);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_event_status_history_changed_by ON event_status_history (changed_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_event_status_history_event_id_changed_at ON event_status_history (event_id, changed_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_events_category_id ON events (category_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_events_organizer_id ON events (organizer_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_events_public_listing ON events (starts_at) WHERE deleted_at IS NULL AND visibility = 'Public' AND status = 'Published';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_events_status ON events (status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_events_slug ON events (slug) WHERE deleted_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_expenses_budget_id_incurred_at ON expenses (budget_id, incurred_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_expenses_budget_item_id ON expenses (budget_item_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_expenses_receipt_attachment_id ON expenses (receipt_attachment_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_expenses_recorded_by ON expenses (recorded_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_file_attachments_entity ON file_attachments (entity_type, entity_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_file_attachments_owner_id ON file_attachments (owner_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_file_attachments_storage_key ON file_attachments (storage_key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_idempotency_keys_expires_at ON idempotency_keys (expires_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_idempotency_keys_user_id ON idempotency_keys (user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_notifications_user_id_read_at_created_at ON notifications (user_id, read_at, created_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_outbox_messages_unprocessed ON outbox_messages (next_attempt_at) WHERE processed_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_permissions_module ON permissions (module);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_permissions_code ON permissions (code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_refresh_tokens_expires_at ON refresh_tokens (expires_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_refresh_tokens_family_id ON refresh_tokens (family_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_refresh_tokens_replaced_by_token_id ON refresh_tokens (replaced_by_token_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_refresh_tokens_user_id ON refresh_tokens (user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_refresh_tokens_token_hash ON refresh_tokens (token_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_resource_allocations_confirmed_by ON resource_allocations (confirmed_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_resource_allocations_event_id ON resource_allocations (event_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_resource_allocations_hold_expiry ON resource_allocations (hold_expires_at) WHERE status = 'Held';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_resource_allocations_proposal_id ON resource_allocations (proposal_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_resource_movements_allocation_id ON resource_movements (allocation_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_resource_movements_equipment_unit_id ON resource_movements (equipment_unit_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_resource_movements_performed_by ON resource_movements (performed_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_role_claims_role_id ON role_claims (role_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_role_permissions_permission_id ON role_permissions (permission_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_roles_normalized_name ON roles (normalized_name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_system_settings_updated_by ON system_settings (updated_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_ticket_types_event_id_name ON ticket_types (event_id, name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_tickets_code ON tickets (code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_tickets_registration_id ON tickets (registration_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_user_claims_user_id ON user_claims (user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_user_logins_user_id ON user_logins (user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_user_roles_role_id ON user_roles (role_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_users_normalized_email ON users (normalized_email);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_users_normalized_user_name ON users (normalized_user_name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_venue_feature_links_feature_id ON venue_feature_links (feature_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_venue_features_code ON venue_features (code);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_venue_reservations_confirmed_by ON venue_reservations (confirmed_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_venue_reservations_event_id ON venue_reservations (event_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_venue_reservations_hold_expiry ON venue_reservations (hold_expires_at) WHERE status = 'Held';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_venue_reservations_proposal_id ON venue_reservations (proposal_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_venues_city ON venues (city);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_venues_manager_id ON venues (manager_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_venues_slug ON venues (slug) WHERE deleted_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_waitlist_event_id ON waitlist (event_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_waitlist_next ON waitlist (ticket_type_id, position) WHERE promoted_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE INDEX ix_waitlist_user_id ON waitlist (user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_waitlist_active ON waitlist (event_id, user_id) WHERE promoted_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    CREATE UNIQUE INDEX ux_waitlist_ticket_type_id_position ON waitlist (ticket_type_id, position);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161134_InitialSchema') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261211161134_InitialSchema', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE EXTENSION IF NOT EXISTS btree_gist;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    ALTER TABLE venue_reservations
      ADD CONSTRAINT ex_venue_reservations_no_overlap
      EXCLUDE USING gist (venue_id WITH =, during WITH &&)
      WHERE (status IN ('Held', 'Confirmed'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    ALTER TABLE venue_blocks
      ADD CONSTRAINT ex_venue_blocks_no_overlap
      EXCLUDE USING gist (venue_id WITH =, during WITH &&);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE INDEX ix_resource_allocations_equipment_id_during
      ON resource_allocations USING gist (equipment_id, during);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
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
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_venue_reservations_block_overlap
      BEFORE INSERT OR UPDATE OF venue_id, during, status ON venue_reservations
      FOR EACH ROW EXECUTE FUNCTION fn_venue_block_reservation_guard();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_venue_blocks_reservation_overlap
      BEFORE INSERT OR UPDATE OF venue_id, during ON venue_blocks
      FOR EACH ROW EXECUTE FUNCTION fn_venue_block_reservation_guard();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE OR REPLACE FUNCTION fn_reject_modification()
    RETURNS trigger
    LANGUAGE plpgsql
    AS $$
    BEGIN
      RAISE EXCEPTION '% is append-only', TG_TABLE_NAME
        USING ERRCODE = 'EF003', HINT = 'append_only_table';
    END;
    $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_audit_logs_append_only
      BEFORE UPDATE OR DELETE ON audit_logs
      FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_audit_logs_no_truncate
      BEFORE TRUNCATE ON audit_logs
      FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_approval_decisions_append_only
      BEFORE UPDATE OR DELETE ON approval_decisions
      FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_approval_decisions_no_truncate
      BEFORE TRUNCATE ON approval_decisions
      FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_event_status_history_append_only
      BEFORE UPDATE OR DELETE ON event_status_history
      FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_event_status_history_no_truncate
      BEFORE TRUNCATE ON event_status_history
      FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_check_ins_append_only
      BEFORE UPDATE OR DELETE ON check_ins
      FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_check_ins_no_truncate
      BEFORE TRUNCATE ON check_ins
      FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_resource_movements_append_only
      BEFORE UPDATE OR DELETE ON resource_movements
      FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_resource_movements_no_truncate
      BEFORE TRUNCATE ON resource_movements
      FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_ai_tool_calls_append_only
      BEFORE UPDATE OR DELETE ON ai_tool_calls
      FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_ai_tool_calls_no_truncate
      BEFORE TRUNCATE ON ai_tool_calls
      FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_ai_validation_results_append_only
      BEFORE UPDATE OR DELETE ON ai_validation_results
      FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_ai_validation_results_no_truncate
      BEFORE TRUNCATE ON ai_validation_results
      FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_ai_proposal_items_append_only
      BEFORE UPDATE OR DELETE ON ai_proposal_items
      FOR EACH ROW EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_ai_proposal_items_no_truncate
      BEFORE TRUNCATE ON ai_proposal_items
      FOR EACH STATEMENT EXECUTE FUNCTION fn_reject_modification();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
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
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    CREATE TRIGGER tg_ai_proposals_immutable
      BEFORE UPDATE OR DELETE ON ai_proposals
      FOR EACH ROW EXECUTE FUNCTION fn_ai_proposals_immutable();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261211161415_ExtensionsExclusionsTriggers') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261211161415_ExtensionsExclusionsTriggers', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212115607_BudgetItemRemovalAndSource') THEN
    ALTER TABLE budget_items ADD removed_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212115607_BudgetItemRemovalAndSource') THEN
    ALTER TABLE budget_items ADD removed_by uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212115607_BudgetItemRemovalAndSource') THEN
    ALTER TABLE budget_items ADD source_ref character varying(100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212115607_BudgetItemRemovalAndSource') THEN
    CREATE INDEX ix_budget_items_removed_by ON budget_items (removed_by);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212115607_BudgetItemRemovalAndSource') THEN
    CREATE UNIQUE INDEX ux_budget_items_budget_id_source_ref ON budget_items (budget_id, source_ref) WHERE source_ref IS NOT NULL AND removed_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212115607_BudgetItemRemovalAndSource') THEN
    ALTER TABLE budget_items ADD CONSTRAINT ck_budget_items_removed CHECK ((removed_at IS NULL) = (removed_by IS NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212115607_BudgetItemRemovalAndSource') THEN
    ALTER TABLE budget_items ADD CONSTRAINT fk_budget_items_users_removed_by FOREIGN KEY (removed_by) REFERENCES users (id) ON DELETE RESTRICT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261212115607_BudgetItemRemovalAndSource') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261212115607_BudgetItemRemovalAndSource', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213043935_OutboxIndexes') THEN
    CREATE INDEX ix_outbox_messages_processed_at ON outbox_messages (processed_at) WHERE processed_at IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213043935_OutboxIndexes') THEN
    CREATE INDEX ix_outbox_messages_approval_reminder ON outbox_messages ((payload->>'approvalRequestId'), occurred_at) WHERE type = 'approval.reminder';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213043935_OutboxIndexes') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261213043935_OutboxIndexes', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    DROP INDEX ix_device_tokens_user_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    DROP INDEX ux_device_tokens_token;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    ALTER TABLE device_tokens DROP CONSTRAINT ck_device_tokens_platform_enum;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    ALTER TABLE device_tokens ALTER COLUMN token DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    ALTER TABLE device_tokens ADD revoked_at timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    ALTER TABLE device_tokens ADD session_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    ALTER TABLE device_tokens ADD token_hash bytea NOT NULL DEFAULT BYTEA E'\\x';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    DELETE FROM device_tokens WHERE platform = 'Web';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    UPDATE device_tokens SET token_hash = sha256(convert_to(token, 'UTF8'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    CREATE INDEX ix_device_tokens_session_id ON device_tokens (session_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    CREATE INDEX ix_device_tokens_token_hash ON device_tokens (token_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    CREATE UNIQUE INDEX ux_device_tokens_user_id_token_hash ON device_tokens (user_id, token_hash);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    ALTER TABLE device_tokens ADD CONSTRAINT ck_device_tokens_platform_enum CHECK (platform IN ('Android', 'iOS'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261213142801_DeviceTokenSessions') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261213142801_DeviceTokenSessions', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    ALTER TABLE ai_workflows DROP CONSTRAINT ck_ai_workflows_status_enum;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    ALTER TABLE ai_workflows ADD attempt_count integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    ALTER TABLE ai_workflows ADD correlation_id character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    ALTER TABLE ai_workflows ADD dispatch_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    ALTER TABLE ai_workflows ADD progress_percent integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    ALTER TABLE ai_workflows ADD progress_step character varying(64);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    ALTER TABLE ai_workflows ADD CONSTRAINT ck_ai_workflows_attempt_count CHECK (attempt_count >= 0);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    ALTER TABLE ai_workflows ADD CONSTRAINT ck_ai_workflows_progress_percent CHECK (progress_percent BETWEEN 0 AND 100);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    ALTER TABLE ai_workflows ADD CONSTRAINT ck_ai_workflows_status_enum CHECK (status IN ('Queued', 'Running', 'Succeeded', 'Failed', 'TimedOut', 'Cancelled', 'AwaitingReview'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261214075647_AiRunLifecycle') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261214075647_AiRunLifecycle', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261218101145_RunKind') THEN
    ALTER TABLE ai_workflows ADD kind character varying(32) NOT NULL DEFAULT 'planning';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261218101145_RunKind') THEN
    UPDATE ai_workflows w SET kind = 'venue_search'
     WHERE EXISTS (SELECT 1 FROM ai_workflow_steps s
                    WHERE s.workflow_id = w.id AND s.agent = 'venue' AND s.step_key = 'venue_search');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261218101145_RunKind') THEN
    CREATE UNIQUE INDEX ux_ai_workflows_one_active_per_event_kind ON ai_workflows (event_id, kind) WHERE status IN ('Queued', 'Running');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261218101145_RunKind') THEN
    DROP INDEX ux_ai_workflows_one_active_per_event;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261218101145_RunKind') THEN
    ALTER TABLE ai_workflows ADD CONSTRAINT ck_ai_workflows_kind CHECK (kind IN ('planning', 'venue_search', 'resource_search'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261218101145_RunKind') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261218101145_RunKind', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261218130630_BudgetCheckKind') THEN
    ALTER TABLE ai_workflows DROP CONSTRAINT ck_ai_workflows_kind;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261218130630_BudgetCheckKind') THEN
    ALTER TABLE ai_workflows ADD CONSTRAINT ck_ai_workflows_kind CHECK (kind IN ('planning', 'venue_search', 'resource_search', 'budget_check'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261218130630_BudgetCheckKind') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261218130630_BudgetCheckKind', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261220083600_ListIndexes') THEN
    CREATE INDEX IF NOT EXISTS ix_audit_logs_occurred_at_id ON audit_logs (occurred_at DESC, id DESC);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261220083600_ListIndexes') THEN
    CREATE INDEX IF NOT EXISTS ix_events_starts_at_id ON events (starts_at DESC, id) WHERE deleted_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261220083600_ListIndexes') THEN
    CREATE INDEX IF NOT EXISTS ix_budget_items_live_amount ON budget_items (budget_id) INCLUDE (amount) WHERE removed_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261220083600_ListIndexes') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261220083600_ListIndexes', '10.0.16');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261220142921_DataProtectionKeys') THEN
    CREATE TABLE data_protection_keys (
        id integer GENERATED BY DEFAULT AS IDENTITY,
        friendly_name text,
        xml text,
        CONSTRAINT pk_data_protection_keys PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "migration_id" = '20261220142921_DataProtectionKeys') THEN
    INSERT INTO "__EFMigrationsHistory" (migration_id, product_version)
    VALUES ('20261220142921_DataProtectionKeys', '10.0.16');
    END IF;
END $EF$;
COMMIT;

