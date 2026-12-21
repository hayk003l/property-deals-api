SELECT 'CREATE ROLE property_deals_migrator LOGIN'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'property_deals_migrator')
\gexec

SELECT 'CREATE ROLE property_deals_app LOGIN'
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'property_deals_app')
\gexec

ALTER ROLE property_deals_migrator WITH LOGIN PASSWORD :'migrator_password';
ALTER ROLE property_deals_app WITH LOGIN PASSWORD :'app_password';

GRANT property_deals_migrator TO :"admin_user" WITH INHERIT TRUE, SET TRUE;

REVOKE ALL ON DATABASE :"db_name" FROM PUBLIC;
GRANT CONNECT ON DATABASE :"db_name" TO property_deals_migrator, property_deals_app;

REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE, CREATE ON SCHEMA public TO property_deals_migrator;
GRANT USAGE ON SCHEMA public TO property_deals_app;

ALTER DEFAULT PRIVILEGES FOR ROLE property_deals_migrator IN SCHEMA public
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO property_deals_app;
ALTER DEFAULT PRIVILEGES FOR ROLE property_deals_migrator IN SCHEMA public
    GRANT USAGE, SELECT ON SEQUENCES TO property_deals_app;

GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO property_deals_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO property_deals_app;
