FROM mcr.microsoft.com/dotnet/runtime:10.0

RUN apt-get update \
    && apt-get install -y --no-install-recommends afl++ \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --create-home --uid 10001 --user-group fuzz

WORKDIR /app
COPY . .

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
ENV HOME=/tmp
ENV TMPDIR=/tmp
ENTRYPOINT ["afl-fuzz"]
USER 10001:10001
