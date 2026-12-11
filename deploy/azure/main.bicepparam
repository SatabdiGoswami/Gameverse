using './main.bicep'

param location = 'centralindia'
param namePrefix = 'gameverse'
param operatorObjectId = readEnvironmentVariable('AZURE_OPERATOR_OBJECT_ID')
param operatorCidr = readEnvironmentVariable('AZURE_OPERATOR_CIDR')
param databasePassword = readEnvironmentVariable('GAMEVERSE_DATABASE_PASSWORD')
param jwtKey = readEnvironmentVariable('GAMEVERSE_JWT_KEY')
