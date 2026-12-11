# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
RUN --mount=type=bind,source=src/Cems,target=/source,rw \
    dotnet publish /source/Cems.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
COPY --from=build /app/ /app/
COPY --chmod=755 deploy/origin/start.sh /usr/local/bin/cems-start
ENV ASPNETCORE_HTTP_PORTS=8080 Campus__DataDirectory=/var/lib/cems/data
EXPOSE 8080
ENTRYPOINT ["/usr/local/bin/cems-start"]
