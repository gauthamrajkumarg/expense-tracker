#!/bin/sh
set -eu

mongo_ready() {
    mongosh --quiet --username "$MONGO_INITDB_ROOT_USERNAME" --password "$MONGO_INITDB_ROOT_PASSWORD" \
        --authenticationDatabase admin --eval '
        try {
            if (!db.hello().setName) rs.initiate({_id: "rs0", members: [{_id: 0, host: "localhost:27017"}]});
            if (db.adminCommand({ping: 1}).ok === 1 && db.hello().isWritablePrimary) quit(0);
        } catch (_) {}
        quit(1);' >/dev/null 2>&1
}

if [ "${1:-}" = "health" ]; then
    mongo_ready
    exit $?
fi

for value in "$MONGO_INITDB_ROOT_USERNAME" "$MONGO_INITDB_ROOT_PASSWORD"; do
    if [ "$value" = "__SET_IN_IGNORED_DOT_ENV__" ]; then
        echo 'Set Mongo credentials in ignored local settings' >&2
        exit 1
    fi
done

# A private deterministic node key keeps restarts idempotent. No secret is committed.
umask 077
printf '%s' "$MONGO_INITDB_ROOT_PASSWORD" | sha256sum | cut -d ' ' -f 1 > /tmp/ledger-mongo.key
chown mongodb:mongodb /tmp/ledger-mongo.key
chmod 400 /tmp/ledger-mongo.key

# Aspire's built-in ping check does not initialize replicas. Bootstrap in both launch paths.
(
    until mongo_ready; do sleep 1; done
) &
exec /usr/local/bin/docker-entrypoint.sh mongod --auth --bind_ip_all --replSet rs0 --keyFile /tmp/ledger-mongo.key
