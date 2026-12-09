Pending (0) ──claim──▶ Sending (1) ──success──▶ Sent (2)
                          │
                          ├──fail, attempts < MaxAttempts──▶ Pending (0), next_attempt_at = now + backoff
                          ├──fail, attempts ≥ MaxAttempts──▶ Failed (3)
                          └──lease истёк (крэш) ────────────▶ подбирается снова (recovery)

- next_attempt_at timestamptz NOT NULL — «не пытаться раньше этого момента». На insert = scheduled_at. При retry = now + backoff. По нему строится picker-индекс.
- locked_until — аренда конкретного воркера; если истекла — письмо снова можно подобрать (защита от крэша).
- attempts инкрементится на claim (каждый захват = попытка). Это осознанный компромисс: крэш воркера тоже считается попыткой — иначе при падающем воркере получаем бесконечный retry. Цена — теоретически до MaxAttempts дублей при серии крэшей. См. риски ниже.