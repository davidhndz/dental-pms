FROM node:22-bookworm-slim AS client
WORKDIR /client
COPY src/client/package*.json ./
RUN npm ci
COPY src/client/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS server
WORKDIR /source
COPY src/server/DentalPMS.Api/DentalPMS.Api.csproj src/server/DentalPMS.Api/packages.lock.json ./
RUN dotnet restore --locked-mode
COPY src/server/DentalPMS.Api/ ./
RUN dotnet publish --no-restore -c Release -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=server /publish ./
COPY --from=client /client/dist ./wwwroot
RUN mkdir /keys && chown ${APP_UID} /keys
USER ${APP_UID}
EXPOSE 8080
ENTRYPOINT ["dotnet", "DentalPMS.Api.dll"]
