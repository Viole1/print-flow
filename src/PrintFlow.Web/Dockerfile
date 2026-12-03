FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY NuGet.Config .
COPY src/PrintFlow.Web/PrintFlow.Web.csproj src/PrintFlow.Web/
RUN dotnet restore src/PrintFlow.Web/PrintFlow.Web.csproj

COPY src/PrintFlow.Web/ src/PrintFlow.Web/

RUN dotnet publish src/PrintFlow.Web/PrintFlow.Web.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "PrintFlow.Web.dll"]

