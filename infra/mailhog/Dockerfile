# MailHog Dockerfile

FROM golang:1.27-alpine AS builder

ENV CGO_ENABLED=0

RUN apk --no-cache add git ca-certificates \
  && go install github.com/mailhog/MailHog@v1.0.1

FROM alpine:3.25

RUN apk --no-cache upgrade \
  && apk --no-cache add ca-certificates \
  && adduser -D -u 1000 mailhog

COPY --from=builder /go/bin/MailHog /usr/local/bin/MailHog

USER mailhog

WORKDIR /home/mailhog

ENTRYPOINT ["MailHog"]

EXPOSE 1025 8025
