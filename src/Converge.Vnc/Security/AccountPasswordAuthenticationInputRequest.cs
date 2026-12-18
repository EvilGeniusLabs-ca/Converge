namespace MarcusW.VncClient.Security
{
    // Converge: asks for the password of an account on the server (VeNCrypt's
    // X509Plain), as opposed to the VNC password, so the user can be asked the
    // right question
    public class AccountPasswordAuthenticationInputRequest : IAuthenticationInputRequest<PasswordAuthenticationInput>
    {
        public string Username { get; }

        public AccountPasswordAuthenticationInputRequest(string username) => Username = username;
    }
}
