CREATE PROC Web.GlobalView_Del(
	@Name NVARCHAR(50),
	@ViewType TINYINT
)
AS
/* Deletes a view for everyone, for an administrator of the web app.  See Web.GlobalView_Upd */
SET NOCOUNT ON
DELETE DBADash.SavedViews
WHERE UserID = -1
AND ViewType = @ViewType
AND Name = @Name
