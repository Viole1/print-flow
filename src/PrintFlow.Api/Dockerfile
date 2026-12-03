FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY NuGet.Config .
COPY src/PrintFlow.Domain/PrintFlow.Domain.csproj src/PrintFlow.Domain/
COPY src/PrintFlow.Application/PrintFlow.Application.csproj src/PrintFlow.Application/
COPY src/PrintFlow.Infrastructure/PrintFlow.Infrastructure.csproj src/PrintFlow.Infrastructure/
COPY src/PrintFlow.Api/PrintFlow.Api.csproj src/PrintFlow.Api/
RUN dotnet restore src/PrintFlow.Api/PrintFlow.Api.csproj

COPY src/PrintFlow.Domain/ src/PrintFlow.Domain/
COPY src/PrintFlow.Application/ src/PrintFlow.Application/
COPY src/PrintFlow.Infrastructure/ src/PrintFlow.Infrastructure/
COPY src/PrintFlow.Api/ src/PrintFlow.Api/

RUN dotnet publish src/PrintFlow.Api/PrintFlow.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "PrintFlow.Api.dll"]

