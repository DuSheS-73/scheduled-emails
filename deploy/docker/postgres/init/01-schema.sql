CREATE TABLE IF NOT EXISTS email_messages (
    id            uuid          NOT NULL,
    scheduled_at  timestamptz   NOT NULL,
    next_attempt_at  timestamptz NULL,
    status        smallint      NOT NULL,
    attempts      integer       NOT NULL,
    last_error    text          NULL,
    created_at    timestamptz   NOT NULL,
    updated_at    timestamptz   NOT NULL,
    locked_by     varchar(64)   NULL,
    locked_until  timestamptz   NULL,
    recipient     varchar(254)  NOT NULL,
    body          text          NOT NULL,

    CONSTRAINT pk_email_messages PRIMARY KEY (id)
);

CREATE INDEX IF NOT EXISTS ix_email_messages_ready
    ON email_messages (next_attempt_at)
    WHERE status IN (0, 1);

CREATE INDEX IF NOT EXISTS ix_email_messages_created_at
    ON email_messages (created_at);