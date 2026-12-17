# Context is the release directory containing app/ and start-api.sh, never the checkout.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS tools
RUN dotnet tool install Microsoft.DataApiBuilder --version 2.1.7 --tool-path /opt/sql-mcp && /opt/sql-mcp/dab --version
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
FROM rabbitmq:4.4.2@sha256:adbc4978c0a963c7318bae4ba862473c9ed50d0383c647d27ee22de5af5e13e8
COPY --from=runtime /usr/share/dotnet/ /usr/share/dotnet/
COPY --from=tools /opt/sql-mcp/ /opt/sql-mcp/
COPY --from=runtime /usr/lib/x86_64-linux-gnu/libicu* /usr/lib/x86_64-linux-gnu/
# Preserve legacy aliases used by ICU for Windows time zone IDs.
COPY --from=runtime /usr/share/zoneinfo/ /usr/share/zoneinfo/
RUN test -r /usr/share/zoneinfo/America/Buenos_Aires
ENV DOTNET_ROOT=/usr/share/dotnet DOTNET_RUNNING_IN_CONTAINER=true ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_GCHeapHardLimit=18000000 DOTNET_GCConserveMemory=5 MALLOC_ARENA_MAX=2
RUN useradd --uid 1654 --create-home --shell /usr/sbin/nologin app && /usr/share/dotnet/dotnet --list-runtimes
RUN chmod -R a+rX /opt/sql-mcp && gosu app /opt/sql-mcp/dab --version
WORKDIR /app
COPY start-api.sh /usr/local/bin/start-api.sh
COPY app/ ./
EXPOSE 8080
ENTRYPOINT ["/bin/bash", "/usr/local/bin/start-api.sh"]
CMD []
