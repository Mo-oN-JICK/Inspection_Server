CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE TABLE agent_requests (
        id uuid NOT NULL,
        machine_id character varying(100) NOT NULL,
        request_type character varying(100) NOT NULL,
        payload jsonb,
        status character varying(30) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        last_polled_at timestamp with time zone,
        acknowledged_at timestamp with time zone,
        CONSTRAINT "PK_agent_requests" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE TABLE hourly_reports (
        id uuid NOT NULL,
        period_start timestamp with time zone NOT NULL,
        period_end timestamp with time zone NOT NULL,
        machine_id character varying(100) NOT NULL,
        is_registered boolean NOT NULL,
        class_count jsonb,
        cluster jsonb,
        raw_payload jsonb NOT NULL,
        received_at timestamp with time zone NOT NULL,
        CONSTRAINT "PK_hourly_reports" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE TABLE machine_snapshots (
        id uuid NOT NULL,
        snapshot_time timestamp with time zone NOT NULL,
        machine_id character varying(100) NOT NULL,
        is_registered boolean NOT NULL,
        class_count jsonb,
        cluster jsonb,
        raw_payload jsonb NOT NULL,
        received_at timestamp with time zone NOT NULL,
        CONSTRAINT "PK_machine_snapshots" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE TABLE machines (
        machine_id character varying(100) NOT NULL,
        display_name character varying(200),
        created_at timestamp with time zone NOT NULL,
        CONSTRAINT "PK_machines" PRIMARY KEY (machine_id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE TABLE model_change_reports (
        id uuid NOT NULL,
        change_time timestamp with time zone NOT NULL,
        model character varying(200) NOT NULL,
        machine_id character varying(100) NOT NULL,
        is_registered boolean NOT NULL,
        class_count jsonb,
        cluster jsonb,
        raw_payload jsonb NOT NULL,
        received_at timestamp with time zone NOT NULL,
        CONSTRAINT "PK_model_change_reports" PRIMARY KEY (id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE INDEX "IX_agent_requests_machine_id_status" ON agent_requests (machine_id, status);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_hourly_reports_machine_id_period_start_period_end" ON hourly_reports (machine_id, period_start, period_end);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE INDEX "IX_hourly_reports_received_at" ON hourly_reports (received_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_machine_snapshots_machine_id_snapshot_time" ON machine_snapshots (machine_id, snapshot_time);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE INDEX "IX_machine_snapshots_received_at" ON machine_snapshots (received_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_model_change_reports_machine_id_change_time_model" ON model_change_reports (machine_id, change_time, model);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    CREATE INDEX "IX_model_change_reports_received_at" ON model_change_reports (received_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260819072448_InitialCreate') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260819072448_InitialCreate', '9.0.4');
    END IF;
END $EF$;
COMMIT;
