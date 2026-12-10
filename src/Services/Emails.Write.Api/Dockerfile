# See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

# This stage is used when running from VS in fast mode (Default for Debug configuration)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base

USER root
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081


# This stage is used to build the service project
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["src/Services/Emails.Write.Api/Emails.Write.Api.csproj","src/Services/Emails.Write.Api/"]
COPY ["src/BuildingBlocks/WebApi/WebApi.csproj","src/BuildingBlocks/WebApi/"]
COPY ["src/BuildingBlocks/Infrastructure/Infrastructure.csproj","src/BuildingBlocks/Infrastructure/"]
COPY ["src/BuildingBlocks/Application/Application.csproj","src/BuildingBlocks/Application/"]
COPY ["src/BuildingBlocks/Domain/Domain.csproj","src/BuildingBlocks/Domain/"]
RUN dotnet restore "./src/Services/Emails.Write.Api/Emails.Write.Api.csproj"
COPY . .
WORKDIR "/src/src/Services/Emails.Write.Api"
RUN dotnet build "./Emails.Write.Api.csproj" -c $BUILD_CONFIGURATION -o /app/build

# This stage is used to publish the service project to be copied to the final stage
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Emails.Write.Api.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

# This stage is used in production or when running from VS in regular mode (Default when not using the Debug configuration)
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Emails.Write.Api.dll"]