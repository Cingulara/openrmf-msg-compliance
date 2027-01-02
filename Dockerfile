FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build-env
ARG TARGETARCH
WORKDIR /app

# Map Docker's TARGETARCH to .NET's Alpine RID
RUN case "$TARGETARCH" in \
        amd64) echo "linux-musl-x64" > /tmp/rid ;; \
        arm64) echo "linux-musl-arm64" > /tmp/rid ;; \
        *) echo "Unsupported arch: $TARGETARCH" >&2; exit 1 ;; \
    esac

COPY src/*.csproj ./
RUN dotnet restore -r $(cat /tmp/rid)

COPY src/ ./
RUN dotnet publish -r $(cat /tmp/rid) -c Release -o out --self-contained true

# build runtime image
FROM docker.io/cingulara/openrmf-base:1.15.00
RUN apk update && apk upgrade

RUN mkdir /app
WORKDIR /app
COPY --from=build-env /app/out .
COPY src/nlog.config /app/nlog.config

# Create a group and user
RUN addgroup --system --gid 1001 openrmfgroup \
&& adduser --system -u 1001 --ingroup openrmfgroup --shell /bin/sh openrmfuser
RUN chown openrmfuser:openrmfgroup /app

USER 1001
ENTRYPOINT ["./openrmf-msg-compliance"]

LABEL org.opencontainers.image.source=https://github.com/Cingulara/openrmf-msg-compliance
LABEL org.opencontainers.image.authors="dale.bingham@cingulara.com"
LABEL org.opencontainers.image.description="This is the complaince CCI message client to capture pub/sub messages and react accordingly for OpenRMF OSS"
LABEL org.opencontainers.image.vendor="Cingulara LLC and Tutela LLC"
LABEL org.opencontainers.image.title="OpenRMF OSS Compliance Message Client"