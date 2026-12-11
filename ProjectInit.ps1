mkdir RidePulse
cd RidePulse

dotnet new sln -n RidePulse
dotnet new webapi -n RidePulse.Api -f net10.0

dotnet sln add RidePulse.Api

cd RidePulse.Api

dotnet add package Akka
dotnet add package Akka.Hosting