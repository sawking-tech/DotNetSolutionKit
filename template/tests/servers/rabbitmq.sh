#!/usr/bin/env bash
# The RabbitMQ the integration tests run on, with management plugin enabled and a fixed test cookie.
#   bash tests/servers/rabbitmq.sh start | ready | logs | down      (or all of them: bash tests/servers/up.sh)
set -euo pipefail
# Git Bash on Windows rewrites container paths such as /data into Windows paths; this keeps them as they are.
export MSYS_NO_PATHCONV=1
case "${1:-}" in
    start)
        docker rm -f tests-rmq >/dev/null 2>&1 || true
        docker run -d --name tests-rmq -p 15673:5672 \
            -e RABBITMQ_DEFAULT_USER=guest \
            -e RABBITMQ_DEFAULT_PASS=guest \
            -e RABBITMQ_ERLANG_COOKIE=test-do-not-use-cookie \
            rabbitmq:3-management-alpine >/dev/null
        echo "TEST_RABBITMQ=Host=localhost;Port=15673;VirtualHost=/;UserName=guest;Password=guest" ;;
    ready) docker exec -u rabbitmq tests-rmq rabbitmq-diagnostics -q check_port_connectivity >/dev/null 2>&1 ;;
    logs) docker logs tests-rmq ;;
    down) docker rm -f tests-rmq >/dev/null 2>&1 || true ;;
    *) echo "usage: $0 start|ready|logs|down" >&2; exit 2 ;;
esac
